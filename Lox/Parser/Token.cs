using Lox.Runtime;

namespace Lox.Parser;

/// <param name="Column">1-based column of the token's first character.</param>
public record Token(TokenType Type, string Lexeme, LoxObject? Literal, int Line, int Column = 0);
