using System.Diagnostics;
using System.Globalization;
using System.Runtime.ExceptionServices;

namespace Smolt;

/// <summary>
/// The large-stack threads scripts run on, shared by every <see cref="SmoltLang"/>. Starting a
/// thread costs far more than a short run, so a thread that finishes its work waits a while for
/// more before it ends. There is no limit on how many run at once: a run may block for as long as
/// it likes (a debugger pause, <c>input()</c>, a host callback), so work never queues behind
/// another, and a new thread starts whenever none is idle. The threads are background threads, so
/// they never keep a process alive, and an idle one ends after <see cref="IdleTimeout"/>, so a burst
/// of runs doesn't leave threads (and the stack they committed) behind.
/// </summary>
/// <remarks>
/// A host calling a script function many times hands each call to a script thread and waits for
/// it, so the handoff is on its hot path. Waking a sleeping thread costs microseconds, far more
/// than a short call, so for a moment both sides spin instead (<see cref="SpinTime"/>): a thread
/// that has just finished watches for more work, and a caller watches for its work to finish.
/// Only then do they sleep. On a single processor spinning only delays the other thread, so it
/// doesn't happen there.
/// </remarks>
internal static class ScriptThreads
{
    public const int StackSize = 512 * 1024 * 1024;

    /// <summary>How long a thread waits for more work before it ends.</summary>
    public static TimeSpan IdleTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>How long a thread spins for what it waits on before it sleeps.</summary>
    public static TimeSpan SpinTime { get; set; } = TimeSpan.FromMicroseconds(50);

    private static readonly bool canSpin = Environment.ProcessorCount > 1;

    private static readonly Lock gate = new();

    // Waiting threads, the most recently used last: it is taken first, as its stack is warm.
    private static readonly List<Worker> idle = [];

    private static int alive;

    /// <summary>How many script threads exist, running or idle.</summary>
    public static int Alive => Volatile.Read(ref alive);

    /// <summary>How many script threads are waiting for work.</summary>
    public static int Idle
    {
        get
        {
            lock (gate)
                return idle.Count;
        }
    }

    /// <summary>
    /// Runs the action on a script thread and returns at once, then calls <paramref name="then"/>
    /// on that thread once it is free for more work, so whoever <paramref name="then"/> wakes can
    /// start the next run on the same thread. Both run in the caller's execution context (its
    /// culture and any AsyncLocal values, as a new thread would have). Neither may throw: wrap the
    /// action to hand its failure back.
    /// </summary>
    public static void Start(Action action, Action? then = null) => Hand(new Work(action, then));

    /// <summary>Runs the action on a script thread and waits for it, rethrowing what it threw.</summary>
    public static void Run(Action action)
    {
        Work work = new(action, null) { Waited = true };
        Hand(work);
        work.WaitUntilDone();
    }

    // The thread that last ran work this thread waited for, which spins a moment for more.
    [ThreadStatic]
    private static Worker? lastWorker;

    private static void Hand(Work work)
    {
        if (lastWorker is { } held && held.TryTake())
        {
            held.Give(work);
            return;
        }

        lock (gate)
        {
            if (idle.Count > 0)
            {
                Worker worker = idle[^1];
                idle.RemoveAt(idle.Count - 1);
                worker.Taken();
                worker.Give(work);
                return;
            }
        }

        Interlocked.Increment(ref alive);
        try
        {
            new Worker(work).Start();
        }
        catch
        {
            Interlocked.Decrement(ref alive);
            throw;
        }
    }

    /// <summary>Spins until <paramref name="ready"/> says so or <see cref="SpinTime"/> has passed.</summary>
    private static bool SpinUntil<T>(T state, Func<T, bool> ready)
    {
        if (ready(state))
            return true;
        if (!canSpin)
            return false;

        long until = Stopwatch.GetTimestamp() + (long)(SpinTime.TotalSeconds * Stopwatch.Frequency);
        do
        {
            Thread.SpinWait(1);
            if (ready(state))
                return true;
        } while (Stopwatch.GetTimestamp() < until);

        return false;
    }

    private sealed class Work(Action action, Action? then)
    {
        private const int Running = 0;
        private const int Asleep = 1;
        private const int Done = 2;

        private readonly ExecutionContext? context = ExecutionContext.Capture();
        private readonly CultureInfo culture = CultureInfo.CurrentCulture;
        private readonly CultureInfo uiCulture = CultureInfo.CurrentUICulture;

        // For Run: whether the caller waits, how far the work has got, and what it threw.
        public bool Waited { get; init; }

        private int state;
        private ExceptionDispatchInfo? failure;
        private Worker? ranOn;

        public void Run(Worker worker)
        {
            if (context == null)
            {
                RunInCulture(worker);
                return;
            }

            // Run restores the thread's own context afterwards, so nothing a run sets in an
            // AsyncLocal (the culture included) is left for the next run on this thread.
            ExecutionContext.Run(
                context,
                static state =>
                {
                    (Work work, Worker worker) = ((Work, Worker))state!;
                    work.RunInCulture(worker);
                },
                (this, worker)
            );
        }

        private void RunInCulture(Worker worker)
        {
            if (!ReferenceEquals(CultureInfo.CurrentCulture, culture))
                CultureInfo.CurrentCulture = culture;
            if (!ReferenceEquals(CultureInfo.CurrentUICulture, uiCulture))
                CultureInfo.CurrentUICulture = uiCulture;

            if (Waited)
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    failure = ExceptionDispatchInfo.Capture(e);
                }
            }
            else
            {
                action();
            }

            if (Waited)
            {
                // Held for the caller rather than listed: its next call, likely soon, takes it
                // straight back without the gate.
                ranOn = worker;
                worker.Hold();
                Finish();
            }
            else
            {
                worker.Rejoin();
            }

            then?.Invoke();
        }

        private void Finish()
        {
            if (Interlocked.Exchange(ref state, Done) == Asleep)
            {
                lock (this)
                    Monitor.Pulse(this);
            }
        }

        public void WaitUntilDone()
        {
            if (!SpinUntil(this, static work => Volatile.Read(ref work.state) == Done))
            {
                lock (this)
                {
                    // Asleep is set under the lock, which Finish takes to pulse, so the pulse
                    // can't come before the wait starts.
                    if (Interlocked.CompareExchange(ref state, Asleep, Running) == Running)
                    {
                        while (Volatile.Read(ref state) != Done)
                            Monitor.Wait(this);
                    }
                }
            }

            lastWorker = ranOn;
            failure?.Throw();
        }
    }

    private sealed class Worker
    {
        private readonly Thread thread;
        private readonly SemaphoreSlim signal = new(0, 1);
        private Work? next;

        // 1 while the thread sleeps on the signal, so Give knows to release it.
        private int sleeping;

        private const int Working = 0;
        private const int Held = 1;
        private const int Listed = 2;

        // Where the thread is: running work, held for the caller it last ran work for, or listed as idle.
        private int place;

        /// <summary>Takes a held worker for its caller's next work, unless it has listed itself as idle.</summary>
        public bool TryTake() => Interlocked.CompareExchange(ref place, Working, Held) == Held;

        /// <summary>Marks a worker taken off the idle list; called under the gate.</summary>
        public void Taken() => Volatile.Write(ref place, Working);

        public void Hold() => Volatile.Write(ref place, Held);

        public Worker(Work first)
        {
            next = first;
            thread = new Thread(Loop, StackSize) { Name = "Smolt", IsBackground = true };
        }

        public void Start() => thread.Start();

        /// <summary>Hands an idle worker its next work; called under the gate, after taking it off the idle list.</summary>
        public void Give(Work work)
        {
            Volatile.Write(ref next, work);
            if (Interlocked.Exchange(ref sleeping, 0) == 1)
                signal.Release();
        }

        /// <summary>Goes back on the idle list, before the caller hears the work is done.</summary>
        public void Rejoin()
        {
            Volatile.Write(ref place, Listed);
            lock (gate)
                idle.Add(this);
        }

        private void Loop()
        {
            try
            {
                while (true)
                {
                    Work work = Volatile.Read(ref next)!;
                    next = null;
                    work.Run(this);

                    if (SpinUntil(this, static worker => Volatile.Read(ref worker.next) != null))
                        continue;

                    if (Volatile.Read(ref place) == Held)
                    {
                        bool listed;
                        // Under the gate, so a caller that finds it no longer held finds it on
                        // the list, rather than taking another idle thread in between.
                        lock (gate)
                        {
                            listed = Interlocked.CompareExchange(ref place, Listed, Held) == Held;
                            if (listed)
                                idle.Add(this);
                        }

                        if (!listed)
                        {
                            // Its caller took it just now: the work is a moment away.
                            SpinWait wait = default;
                            while (Volatile.Read(ref next) == null)
                                wait.SpinOnce();
                            continue;
                        }
                    }

                    Interlocked.Exchange(ref sleeping, 1);
                    if (Volatile.Read(ref next) != null)
                    {
                        // Given work just as it went to sleep: if the giver saw it sleeping, the
                        // giver released the signal, which must be taken so it isn't left set.
                        if (Interlocked.Exchange(ref sleeping, 0) == 0)
                            signal.Wait();
                        continue;
                    }

                    if (!signal.Wait(IdleTimeout))
                    {
                        lock (gate)
                        {
                            // Still idle: nobody can give it work now, so it may end.
                            if (idle.Remove(this))
                                return;
                        }

                        // Taken off the list just as the wait ended: the work is on its way.
                        signal.Wait();
                    }
                }
            }
            finally
            {
                Interlocked.Decrement(ref alive);
                signal.Dispose();
            }
        }
    }
}
