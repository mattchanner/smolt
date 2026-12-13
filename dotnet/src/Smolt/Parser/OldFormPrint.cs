namespace Smolt.Parser;

/// <summary>
/// A "print x" statement written the old way, before print was a function: the name and the
/// first and last tokens of the value, which "print(x)" wraps in parentheses.
/// </summary>
public sealed record OldFormPrint(Token Print, Token First, Token Last)
{
    /// <summary>The warning the parser reports at the print.</summary>
    public const string Message = "'print x' is deprecated: write print(x).";

    /// <summary>The 1-based line and column just after the value's last character.</summary>
    public (int Line, int Column) End
    {
        get
        {
            int newLine = Last.Lexeme.LastIndexOf('\n');
            return newLine < 0
                ? (Last.Line, Last.Column + Last.Lexeme.Length)
                : (Last.Line + Last.Lexeme.Count(c => c == '\n'), Last.Lexeme.Length - newLine);
        }
    }
}
