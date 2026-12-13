namespace Smolt;

public enum DiagnosticKind
{
    /// <summary>Reported by the scanner or parser.</summary>
    Syntax,

    /// <summary>Reported by the resolver (static scope checks).</summary>
    Semantic,

    /// <summary>Raised while the program was running.</summary>
    Runtime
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
    string Where = "")
{
    /// <summary>The full path of the imported file the error is in; null for the script itself.</summary>
    public string? File { get; init; }

    /// <summary>
    /// True for a problem that won't stop the script running, such as a map key named like a Map
    /// method, or a value that doesn't fit a type hint.
    /// </summary>
    public bool IsWarning { get; init; }

    public override string ToString()
    {
        string line = File == null ? $"line {Line}" : $"{Path.GetFileName(File)} line {Line}";
        return Kind == DiagnosticKind.Runtime
            ? Line > 0 ? $"{Message}\n[{line}]" : Message
            : $"[{line}] {(IsWarning ? "Warning" : "Error")}{Where}: {Message}";
    }
}
