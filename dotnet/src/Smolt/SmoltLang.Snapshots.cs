using Smolt.Runtime;

namespace Smolt;

/// <summary>Taking a SmoltLang's script state after set-up, and putting it back after each use, as a pool does.</summary>
public sealed partial class SmoltLang
{
    /// <summary>
    /// The script's state now, typically after set-up and a first run, for <see cref="Restore"/>
    /// to put back: the globals of the script and of the files it imported, the imported files,
    /// and what those globals reach (lists, maps, sets, instances and closures' variables), so a
    /// change made inside one is undone too. Not the host's own objects, or lists and dictionaries
    /// the host gave in place; not the settings, limits, Random's state or the diagnostics.
    /// </summary>
    /// <exception cref="InvalidOperationException">A run, call or evaluation is in progress.</exception>
    public SmoltSnapshot Snapshot()
    {
        Enter();
        try
        {
            return new SmoltSnapshot(this, interpreter.TakeState());
        }
        finally
        {
            Release();
        }
    }

    /// <summary>
    /// Puts the script's state back as <paramref name="snapshot"/> took it: globals defined since
    /// are removed, the others hold their values again, and lists, maps, sets, instances and
    /// closures' variables they reached hold what they held. Event handlers the script added with
    /// <c>on</c> since are removed (and those it added before stay). Cheap when little changed: it
    /// only compares what didn't. Returns false, changing nothing, when the state can't be put back
    /// because a handler added before the snapshot has since been removed (by
    /// <see cref="Unsubscribe"/>, <see cref="Reset"/> or the script's <c>off</c>), which can't be
    /// added again; a pool then drops this SmoltLang and makes another.
    /// </summary>
    /// <exception cref="ArgumentException">The snapshot is of another SmoltLang.</exception>
    /// <exception cref="InvalidOperationException">A run, call or evaluation is in progress.</exception>
    public bool Restore(SmoltSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Owner != this)
            throw new ArgumentException("The snapshot is of another SmoltLang.", nameof(snapshot));

        Enter();
        try
        {
            return interpreter.RestoreState(snapshot.State);
        }
        finally
        {
            Release();
        }
    }

    /// <summary>Marks this SmoltLang busy for work on the caller's thread, refusing while something runs.</summary>
    private void Enter()
    {
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            throw new InvalidOperationException(
                "This SmoltLang is running a script; wait for it to finish."
            );
    }
}

/// <summary>A SmoltLang's script state at one moment, from <see cref="SmoltLang.Snapshot"/>, for <see cref="SmoltLang.Restore"/>.</summary>
public sealed class SmoltSnapshot
{
    internal SmoltSnapshot(SmoltLang owner, ScriptState state)
    {
        Owner = owner;
        State = state;
    }

    internal SmoltLang Owner { get; }

    internal ScriptState State { get; }

    /// <summary>How many globals it holds, the script's and its imported files', built-ins included.</summary>
    public int Globals => State.GlobalCount;

    /// <summary>
    /// How many lists, maps, sets, instances and closure scopes it holds a copy of. Restoring costs
    /// about this many comparisons and the size of what they hold.
    /// </summary>
    public int Values => State.ValueCount;
}
