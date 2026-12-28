namespace Smolt.Parser;

/// <summary>
/// A "print x" statement written the old way, before print was a function: the name and the
/// first and last tokens of the value, which "print(x)" wraps in parentheses.
/// </summary>
public sealed record OldFormPrint(Token Print, Token First, Token Last)
{
    /// <summary>The error the parser reports at the print.</summary>
    public const string Message = "print is a function: write print(x).";

    /// <summary>The 1-based line and column just after the value's last character.</summary>
    public (int Line, int Column) End => EndOf(Last);

    /// <summary>The 1-based line and column just after a token, which a string may end lines later.</summary>
    internal static (int Line, int Column) EndOf(Token token)
    {
        int newLine = token.Lexeme.LastIndexOf('\n');
        return newLine < 0
            ? (token.Line, token.Column + token.Lexeme.Length)
            : (token.Line + token.Lexeme.Count(c => c == '\n'), token.Lexeme.Length - newLine);
    }
}
