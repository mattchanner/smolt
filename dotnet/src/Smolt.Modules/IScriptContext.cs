namespace Smolt.Modules;

/// <summary>
/// The running script, for module functions that need it: take it as the first parameter.
/// </summary>
public interface IScriptContext
{
    /// <summary>A full path for a path written in the script, which starts from the script's folder.</summary>
    string ResolvePath(string path);

    /// <summary>The script's source of random numbers, which Random.seed replaces.</summary>
    Random Random { get; set; }

    /// <summary>
    /// The clock the script's time comes from: the host's, so its tests can set the time.
    /// Use it rather than <see cref="DateTimeOffset.UtcNow"/> in a module.
    /// </summary>
    TimeProvider Time => TimeProvider.System;

    /// <summary>Where print writes, for a function that has something to tell the user.</summary>
    TextWriter Output { get; }

    /// <summary>The arguments given after the script's name on the command line; empty when there are none.</summary>
    IReadOnlyList<string> Arguments { get; }

    /// <summary>Set when the script is stopped; long-running functions should give up when it is.</summary>
    CancellationToken Cancellation { get; }

    /// <summary>
    /// Calls a function the script passed in (which a module receives as an object), with .NET
    /// values converted as a module function's results are, and returns what it gives back.
    /// </summary>
    object? Invoke(object function, params object?[] arguments);

    /// <summary>
    /// Stops the script if allocating about this many more bytes would take it past the host's
    /// memory limit, before anything is allocated; does nothing when there is no limit. Call it
    /// before building something whose size the script chose, such as a grid of its width and
    /// height, as the limit is otherwise only checked between the script's steps.
    /// </summary>
    void Reserve(long bytes) { }
}
