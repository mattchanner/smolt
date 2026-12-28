namespace Smolt;

public enum DiagnosticKind
{
    /// <summary>Reported by the scanner or parser.</summary>
    Syntax,

    /// <summary>Reported by the resolver (static scope checks).</summary>
    Semantic,

    /// <summary>Raised while the program was running.</summary>
    Runtime,
}

/// <summary>
/// An error found while scanning, parsing, resolving or running a program.
/// </summary>
/// <param name="Line">1-based line, or 0 when the location is unknown.</param>
/// <param name="Column">1-based column, or 0 when unknown.</param>
/// <param name="Length">Length of the offending source text, or 0 when unknown.</param>
/// <param name="Where">Context such as " at 'x'" or " at end"; empty when none.</param>
public record Diagnostic(
    DiagnosticKind Kind,
    int Line,
    int Column,
    int Length,
    string Message,
    string Where = ""
)
{
    /// <summary>The full path of the imported file the error is in; null for the script itself.</summary>
    public string? File { get; init; }

    /// <summary>
    /// True for a problem that won't stop the script running, such as a map key named like a Map
    /// method, or a value that doesn't fit a type hint.
    /// </summary>
    public bool IsWarning { get; init; }

    /// <summary>True for a warning about code that could be removed, which an editor may show faded.</summary>
    public bool IsUnnecessary { get; init; }

    /// <summary>
    /// For a runtime error: the script's calls in progress when it happened, innermost first,
    /// ending with the script's top level when that made the outermost call. Empty for other kinds.
    /// At most <see cref="ScriptStackFrame.Most"/> frames: the innermost and the outermost.
    /// </summary>
    public IReadOnlyList<ScriptStackFrame> StackTrace { get; init; } = [];

    /// <summary>How many frames were left out of <see cref="StackTrace"/>, from the middle, after the innermost 40.</summary>
    public int OmittedFrames { get; init; }

    public override string ToString()
    {
        string line = File == null ? $"line {Line}" : $"{Path.GetFileName(File)} line {Line}";
        return Kind == DiagnosticKind.Runtime
            ? Line > 0
                ? $"{Message}\n[{line}]"
                : Message
            : $"[{line}] {(IsWarning ? "Warning" : "Error")}{Where}: {Message}";
    }
}

/// <summary>One call in a runtime error's stack trace: the function and where it was in it.</summary>
/// <param name="Function">The function's name; "&lt;lambda&gt;" for a lambda, "script" for a file's top level, or an imported file's name for its top level.</param>
/// <param name="File">The full path of the file, or null for the script itself.</param>
/// <param name="Line">1-based line, or 0 when unknown.</param>
/// <param name="Column">1-based column, or 0 when unknown.</param>
public sealed record ScriptStackFrame(string Function, string? File, int Line, int Column)
{
    /// <summary>The most frames a <see cref="Diagnostic.StackTrace"/> keeps: the innermost 40 and the outermost 10.</summary>
    public const int Most = 50;

    /// <summary>"area (shapes.smolt line 3)".</summary>
    public override string ToString() =>
        $"{Function} ({(File == null ? "" : System.IO.Path.GetFileName(File) + " ")}line {Line})";

    /// <summary>A trace cut down to <see cref="Most"/> frames, and how many were left out of the middle.</summary>
    internal static (IReadOnlyList<ScriptStackFrame> Frames, int Omitted) Trimmed(
        List<ScriptStackFrame> trace
    ) => trace.Count <= Most ? (trace, 0) : ([.. trace[..40], .. trace[^10..]], trace.Count - Most);
}
