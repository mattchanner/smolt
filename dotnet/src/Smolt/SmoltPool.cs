using System.Collections.Concurrent;

namespace Smolt;

/// <summary>
/// SmoltLangs for one script, each set up and with the script run once, ready to be called from
/// many threads at once (one per web request, say). A SmoltLang does one thing at a time, so a
/// caller rents one, calls into it and gives it back, and the pool puts its script's state back
/// as it was after set-up (<see cref="SmoltLang.Restore"/>) before anyone else gets it: a call
/// that changed globals, failed part way or hit a limit leaves nothing behind. More are made when
/// every one is in use; at most <see cref="Size"/> are kept idle. One pool per script, since one
/// SmoltLang holds one script's globals.
/// </summary>
public sealed class SmoltPool : IDisposable
{
    private readonly Func<CancellationToken, Task<SmoltLang>> create;
    private readonly ConcurrentStack<Ready> idle = new();
    private int idleCount;
    private volatile bool disposed;

    // Set when making one failed as the script loaded (a mistake, or an error or limit as it ran),
    // so later rents fail at once with the same problem instead of running the script again.
    private volatile ScriptException? failure;

    internal sealed record Ready(SmoltLang Smolt, SmoltSnapshot Snapshot);

    /// <summary>A pool whose SmoltLangs <paramref name="create"/> makes, set up and with the script run.</summary>
    /// <param name="create">
    /// Makes a SmoltLang, sets it up and runs the script in it; it may be called from several
    /// threads at once. Errors the run left in <see cref="SmoltLang.Diagnostics"/>, or a
    /// <see cref="ScriptException"/> it throws, mean the script fails to load, which the pool
    /// remembers (<see cref="Failure"/>).
    /// </param>
    /// <param name="size">The most SmoltLangs kept idle; more are made while all of them are in use.</param>
    public SmoltPool(Func<CancellationToken, Task<SmoltLang>> create, int size)
    {
        ArgumentNullException.ThrowIfNull(create);
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        this.create = create;
        Size = size;
    }

    /// <summary>
    /// A pool for a compiled script: each SmoltLang is made and set up by <paramref name="setUp"/>
    /// (which may be called from several threads at once), then runs the script.
    /// </summary>
    /// <param name="script">The script, compiled once with <see cref="SmoltLang.Compile(string, string?)"/>.</param>
    /// <param name="setUp">Makes a SmoltLang with what the host gives the script: limits, types, globals.</param>
    /// <param name="size">The most SmoltLangs kept idle.</param>
    public SmoltPool(SmoltScript script, Func<SmoltLang> setUp, int size)
        : this(
            async cancellationToken =>
            {
                SmoltLang smolt = setUp();
                await smolt.RunAsync(script, cancellationToken);
                return smolt;
            },
            size
        )
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(setUp);
    }

    /// <summary>The most SmoltLangs kept idle.</summary>
    public int Size { get; }

    /// <summary>How many SmoltLangs are idle now.</summary>
    public int Idle => Volatile.Read(ref idleCount);

    /// <summary>Why the script failed to load, which every rent now throws; null while it hasn't.</summary>
    public ScriptException? Failure => failure;

    /// <summary>
    /// A SmoltLang to call into, idle or newly made, until the lease is disposed. Making one runs
    /// the script, on its own thread, without blocking the caller.
    /// </summary>
    /// <exception cref="ScriptException">The script failed to load, now or before (<see cref="Failure"/>).</exception>
    /// <exception cref="ObjectDisposedException">The pool has been disposed.</exception>
    public async Task<Lease> RentAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (failure is { } failed)
            throw failed;

        if (idle.TryPop(out Ready? ready))
        {
            Interlocked.Decrement(ref idleCount);
            return new Lease(this, ready);
        }

        return new Lease(this, await MakeAsync(cancellationToken));
    }

    /// <summary>
    /// Makes one SmoltLang ahead of the first rent and keeps it idle, so a script that fails to
    /// load is found at start-up. Doesn't throw for that: the failure is <see cref="Failure"/>.
    /// </summary>
    public async Task WarmAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            Return(await RentAsync(cancellationToken));
        }
        catch (ScriptException)
        {
            // Kept in Failure; each rent throws it.
        }
    }

    /// <summary>Rents one, calls a function the script defined and gives it back: see <see cref="SmoltLang.CallAsync(string, CancellationToken, object?[])"/>.</summary>
    public async Task<object?> CallAsync(
        string function,
        CancellationToken cancellationToken,
        params object?[] arguments
    )
    {
        using Lease lease = await RentAsync(cancellationToken);
        return await lease.Smolt.CallAsync(function, cancellationToken, arguments);
    }

    /// <summary>As <see cref="CallAsync(string, CancellationToken, object?[])"/>, converting the result as <see cref="SmoltLang.CallAsync{T}(string, CancellationToken, object?[])"/> does.</summary>
    public async Task<T> CallAsync<T>(
        string function,
        CancellationToken cancellationToken,
        params object?[] arguments
    )
    {
        using Lease lease = await RentAsync(cancellationToken);
        return await lease.Smolt.CallAsync<T>(function, cancellationToken, arguments);
    }

    /// <summary>Gives a rented SmoltLang back, as disposing the lease does.</summary>
    public void Return(Lease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        lease.Dispose();
    }

    /// <summary>
    /// Drops the idle SmoltLangs, removing the event handlers their scripts added; those rented
    /// now are dropped as they come back. Rents after this throw.
    /// </summary>
    public void Dispose()
    {
        disposed = true;
        while (idle.TryPop(out Ready? ready))
        {
            Interlocked.Decrement(ref idleCount);
            Drop(ready.Smolt);
        }
    }

    private async Task<Ready> MakeAsync(CancellationToken cancellationToken)
    {
        SmoltLang smolt;
        try
        {
            smolt = await create(cancellationToken);
            if (smolt.HasError || smolt.HasRuntimeError)
                throw new ScriptException([.. smolt.Diagnostics.Where(d => !d.IsWarning)]);
        }
        catch (ScriptException e) when (!cancellationToken.IsCancellationRequested)
        {
            failure ??= e;
            throw;
        }

        return new Ready(smolt, smolt.Snapshot());
    }

    /// <summary>Puts the state back and keeps it if there's room; drops it when that can't be done.</summary>
    private void Release(Ready ready)
    {
        bool restored;
        try
        {
            restored = !disposed && ready.Smolt.Restore(ready.Snapshot);
        }
        catch (InvalidOperationException)
        {
            // Still running: given back too soon, or busy with an event raised on another thread.
            restored = false;
        }

        if (restored && Interlocked.Increment(ref idleCount) <= Size)
        {
            idle.Push(ready);
            // Disposed meanwhile: don't leave it behind.
            if (disposed)
                Dispose();
            return;
        }

        if (restored)
            Interlocked.Decrement(ref idleCount);
        Drop(ready.Smolt);
    }

    private static void Drop(SmoltLang smolt) => smolt.Unsubscribe();

    /// <summary>A SmoltLang rented from a pool, which goes back when the lease is disposed.</summary>
    public sealed class Lease : IDisposable
    {
        private readonly SmoltPool pool;
        private Ready? ready;

        internal Lease(SmoltPool pool, Ready ready)
        {
            this.pool = pool;
            this.ready = ready;
            Smolt = ready.Smolt;
        }

        /// <summary>The SmoltLang, set up and with the script run; don't use it after the lease is disposed.</summary>
        public SmoltLang Smolt { get; }

        /// <summary>Gives the SmoltLang back to the pool, which puts its script's state back. Only the first call does anything.</summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref ready, null) is { } given)
                pool.Release(given);
        }
    }
}
