using Smolt.Runtime;

namespace Smolt.Parser;

/// <param name="Column">1-based column of the token's first character.</param>
public record Token(TokenType Type, string Lexeme, SmoltObject? Literal, int Line, int Column = 0)
{
    /// <summary>The full path of the file the token came from; null for the script being run or edited.</summary>
    public string? File { get; init; }
}
