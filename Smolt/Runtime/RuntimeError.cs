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
