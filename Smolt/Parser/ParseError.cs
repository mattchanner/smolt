namespace Smolt.Parser;

/// <summary>Thrown to unwind the parser to a statement boundary after a syntax error.</summary>
public class ParseError(Token token, string message) : Exception(message)
{
    public Token Token => token;
}
