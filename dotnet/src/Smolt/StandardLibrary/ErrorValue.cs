using Smolt.Modules;
using Smolt.Runtime;

namespace Smolt.StandardLibrary;

/// <summary>
/// An error as a script sees it: what a catch block receives for one of the interpreter's own
/// errors, and what Error(message) makes for a script to throw. It prints as its message, so
/// code that printed or joined the message string still reads the same.
/// </summary>
[Doc(
    "An error: what catch receives when something goes wrong at run time, and what Error(message) makes to throw. It prints as its message."
)]
public sealed class ErrorValue
{
    public ErrorValue(string message, string kind = ErrorKinds.Error, object? cause = null)
    {
        Cause = cause;
        Message = message;
        Kind = kind;
    }

    internal ErrorValue(RuntimeError error)
    {
        Message = error.Message;
        Kind = error.Kind;
        Line = error.Token is { Line: > 0 } token ? token.Line : null;
        Column = error.Token is { Line: > 0 } at ? at.Column : null;
        File = error.Token?.File;
        Stack = [.. error.FramesLeft.Select(frame => frame.ToString())];
    }

    [Doc("What went wrong.")]
    public string Message { get; }

    [Doc(
        "What sort of error it is: \"type\", \"name\", \"member\", \"index\", \"arguments\", \"assertion\", \"module\", \"import\", or \"error\" for anything else (and the kind given to Error)."
    )]
    public string Kind { get; }

    [Doc("The error that led to this one, as given to Error, or nil.")]
    public object? Cause { get; }

    [Doc("The line it happened on, or nil when it isn't known.")]
    public int? Line { get; private set; }

    [Doc("The column it happened at, or nil when it isn't known.")]
    public int? Column { get; private set; }

    [Doc("The full path of the imported file it happened in, or nil for the script being run.")]
    public string? File { get; private set; }

    [Doc(
        "The calls the error passed out of on its way to the catch, innermost first, as \"area (line 3)\"."
    )]
    public List<string> Stack { get; } = [];

    /// <summary>The first catch an Error a script made reaches gives it the calls it passed out of.</summary>
    internal void Caught(RuntimeError thrown)
    {
        if (Stack.Count == 0)
            Stack.AddRange(thrown.FramesLeft.Select(frame => frame.ToString()));
    }

    /// <summary>An Error a script made gets the place of the 'throw' that first throws it.</summary>
    internal void ThrownAt(Parser.Token keyword)
    {
        if (Line != null)
            return;
        Line = keyword.Line;
        Column = keyword.Column;
        File = keyword.File;
    }

    public override string ToString() => Message;
}
