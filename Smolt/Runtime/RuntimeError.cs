using Smolt.Parser;

namespace Smolt.Runtime;

public class RuntimeError : Exception
{
    public RuntimeError(string message) : base(message)
    {
    }

    public RuntimeError(Token token, string message) : base(message)
    {
        Token = token;
    }

    /// <summary>Where the error happened; null until the interpreter attributes it.</summary>
    public Token? Token { get; }

    public RuntimeError WithToken(Token token) => Token == null ? new RuntimeError(token, Message) : this;
}

/// <summary>An imported file that has syntax or scope errors, so it can't run.</summary>
/// <param name="Diagnostics">The file's errors, with <see cref="Diagnostic.File"/> set.</param>
public sealed class ImportError(Token path, string file, IReadOnlyList<Diagnostic> diagnostics)
    : RuntimeError(path, $"'{System.IO.Path.GetFileName(file)}' has errors, so it can't be imported.")
{
    public IReadOnlyList<Diagnostic> Diagnostics { get; } = diagnostics.Select(d => d with { File = file }).ToList();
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
