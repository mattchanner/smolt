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
internal static class ScriptThreads
{
    public const int StackSize = 512 * 1024 * 1024;

    /// <summary>How long a thread waits for more work before it ends.</summary>
    public static TimeSpan IdleTimeout { get; set; } = TimeSpan.FromSeconds(10);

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
    public static void Start(Action action, Action? then = null)
    {
        Work work = new(
            action,
            then,
            ExecutionContext.Capture(),
            CultureInfo.CurrentCulture,
            CultureInfo.CurrentUICulture
        );
        lock (gate)
        {
            if (idle.Count > 0)
            {
                Worker worker = idle[^1];
                idle.RemoveAt(idle.Count - 1);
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

    /// <summary>Runs the action on a script thread and waits for it, rethrowing what it threw.</summary>
    public static void Run(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        using ManualResetEventSlim done = new();
        Start(
            () =>
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    failure = ExceptionDispatchInfo.Capture(e);
                }
            },
            done.Set
        );

        done.Wait();
        failure?.Throw();
    }

    private sealed record Work(
        Action Action,
        Action? Then,
        ExecutionContext? Context,
        CultureInfo Culture,
        CultureInfo UICulture
    )
    {
        public void Run(Worker worker)
        {
            if (Context == null)
            {
                RunInCulture(worker);
                return;
            }

            // Run restores the thread's own context afterwards, so nothing a run sets in an
            // AsyncLocal (the culture included) is left for the next run on this thread.
            ExecutionContext.Run(
                Context,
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
            CultureInfo.CurrentCulture = Culture;
            CultureInfo.CurrentUICulture = UICulture;
            Action();
            worker.Rejoin();
            Then?.Invoke();
        }
    }

    private sealed class Worker
    {
        private readonly Thread thread;
        private readonly SemaphoreSlim signal = new(0, 1);
        private Work? next;

        public Worker(Work first)
        {
            next = first;
            thread = new Thread(Loop, StackSize) { Name = "Smolt", IsBackground = true };
        }

        public void Start() => thread.Start();

        /// <summary>Hands an idle worker its next work; called under the gate, after taking it off the idle list.</summary>
        public void Give(Work work)
        {
            next = work;
            signal.Release();
        }

        /// <summary>Goes back on the idle list, before the caller hears the work is done.</summary>
        public void Rejoin()
        {
            lock (gate)
                idle.Add(this);
        }

        private void Loop()
        {
            try
            {
                while (true)
                {
                    Work work = next!;
                    next = null;
                    work.Run(this);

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
