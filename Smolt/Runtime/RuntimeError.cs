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

/// <summary>
/// A value thrown by a script's "throw". Its message is the value's printed form; a catch
/// block receives the value itself.
/// </summary>
public sealed class ThrownError(Token keyword, SmoltObject value)
    : RuntimeError(keyword, value.IsStr ? value.GetString() : value.Repr())
{
    public SmoltObject Value { get; } = value;
}
