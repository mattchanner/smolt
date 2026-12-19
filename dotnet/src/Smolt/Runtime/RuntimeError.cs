using Smolt.Parser;

namespace Smolt.Runtime;

public class RuntimeError : Exception
{
    public RuntimeError(string message)
        : base(message) { }

    public RuntimeError(Token token, string message)
        : base(message)
    {
        Token = token;
    }

    /// <summary>
    /// "Expected 2 arguments but got 3.", with "argument" when exactly one is expected.
    /// </summary>
    internal static string WrongArgumentCount(string expected, int count) =>
        $"Expected {expected} {(expected is "1" or "at least 1" ? "argument" : "arguments")} but got {count}.";

    /// <summary>
    /// What sort of error it is, as a catch block's Error value gives it in 'kind': one of
    /// <see cref="ErrorKinds"/>.
    /// </summary>
    public string Kind { get; init; } = ErrorKinds.Error;

    /// <summary>Where the error happened; null until the interpreter attributes it.</summary>
    public Token? Token { get; private set; }

    /// <summary>Gives the error a place if it has none yet, and returns it.</summary>
    public RuntimeError WithToken(Token token)
    {
        Token ??= token;
        return this;
    }

    // The script's call stack, kept as the error passes out through it, innermost first: the
    // interpreter's exception filters add to it while the error unwinds, so a run that doesn't
    // fail pays nothing for it.
    private List<ScriptStackFrame>? frames;

    // Where the frame the error is leaving stands: the call it made that failed, or null when
    // the error started there (its own token is the place then).
    private Token? site;

    /// <summary>For an exception filter: the error is leaving a call made at the paren. Never catches.</summary>
    internal bool LeftCall(Token paren)
    {
        Token ??= paren;
        site = paren;
        return false;
    }

    /// <summary>For an exception filter: the error is leaving a function, or an imported file's top level. Never catches.</summary>
    /// <param name="calledFrom">For an imported file, its import statement, which is where the next frame out stands.</param>
    internal bool LeftFrame(string name, Token? calledFrom = null)
    {
        Token? at = site ?? Token;
        (frames ??= []).Add(new ScriptStackFrame(name, at?.File, at?.Line ?? 0, at?.Column ?? 0));
        site = calledFrom;
        return false;
    }

    /// <summary>The functions the error has left so far, innermost first: for a catch, those between it and the error.</summary>
    internal IReadOnlyList<ScriptStackFrame> FramesLeft => frames ?? [];

    /// <summary>
    /// The frames the error passed out of, innermost first, ending with the script's top level
    /// when the outermost call was made there (not when the host made it).
    /// </summary>
    internal List<ScriptStackFrame> ScriptFrames()
    {
        List<ScriptStackFrame> trace = frames == null ? [] : [.. frames];
        Token? top = site ?? (trace.Count == 0 ? Token : null);
        if (top is { Line: > 0 })
            trace.Add(new ScriptStackFrame("script", top.File, top.Line, top.Column));
        return trace;
    }

    /// <summary>The same error told another way, keeping its place and stack.</summary>
    internal RuntimeError Retold(string message)
    {
        RuntimeError error =
            Token == null
                ? new RuntimeError(message) { Kind = Kind }
                : new RuntimeError(Token, message) { Kind = Kind };
        error.frames = frames;
        error.site = site;
        return error;
    }
}

/// <summary>
/// The kinds of runtime error, which a script reads as an Error's 'kind' to tell one from
/// another without matching its message.
/// </summary>
public static class ErrorKinds
{
    /// <summary>Anything else, and an Error a script made without a kind.</summary>
    public const string Error = "error";

    /// <summary>A value of the wrong type: an operator's operands, a call to something that isn't a function, a type hint.</summary>
    public const string Type = "type";

    /// <summary>A name that isn't defined, or isn't available to the script.</summary>
    public const string Name = "name";

    /// <summary>A property, method or field that isn't there, is private or can't be set.</summary>
    public const string Member = "member";

    /// <summary>An index outside a list or string.</summary>
    public const string Index = "index";

    /// <summary>The wrong number of arguments.</summary>
    public const string Arguments = "arguments";

    /// <summary>An assert whose condition was false.</summary>
    public const string Assertion = "assertion";

    /// <summary>A module function or a .NET method that failed.</summary>
    public const string Module = "module";

    /// <summary>A file that couldn't be imported.</summary>
    public const string Import = "import";

    /// <summary>
    /// Something the host doesn't let the script do: a request its Http policy doesn't allow, or
    /// a .NET value that would reach reflection.
    /// </summary>
    public const string Refused = "refused";
}

/// <summary>An imported file that has syntax or scope errors, so it can't run.</summary>
public sealed class ImportError(Token path, string file, IReadOnlyList<Diagnostic> diagnostics)
    : RuntimeError(
        path,
        $"'{System.IO.Path.GetFileName(file)}' has errors, so it can't be imported."
    )
{
    /// <summary>The file's errors, with <see cref="Diagnostic.File"/> set.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; } =
        diagnostics.Select(d => d with { File = file }).ToList();
}

/// <summary>
/// A value thrown by a script's "throw". Its message is the value's printed form; a catch
/// block receives the value itself.
/// </summary>
public sealed class ThrownError(Token keyword, SmoltObject value)
    : RuntimeError(keyword, value.IsStr ? value.GetString() : value.Repr())
{
    public SmoltObject Value { get; } = value;
}

/// <summary>
/// Env.exit ending the script with an exit code. It goes out as a stop does, so no catch or
/// finally runs; a run records the code instead of an error, and a host's call reports it.
/// </summary>
public sealed class ScriptExit(int code) : RuntimeError($"The script exited with code {code}.")
{
    public int Code { get; } = code;
}
