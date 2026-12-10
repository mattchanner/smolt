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

    /// <summary>Set when the script is stopped; long-running functions should give up when it is.</summary>
    CancellationToken Cancellation { get; }
}
