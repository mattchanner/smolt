namespace Smolt.Parser;

public enum TokenType
{
    // Single-character tokens.
    LEFT_PAREN,
    RIGHT_PAREN,
    LEFT_BRACE,
    RIGHT_BRACE,
    COMMA,
    DOT,
    MINUS,
    PLUS,
    SEMICOLON,
    SLASH,
    STAR,
    LEFT_SQUARE,
    RIGHT_SQUARE,
    HAT,
    PERCENT,

    // One or two character tokens.
    BANG,
    BANG_EQUAL,
    EQUAL,
    EQUAL_EQUAL,
    ARROW,
    PIPE,
    GREATER,
    GREATER_EQUAL,
    LESS,
    LESS_EQUAL,
    PLUS_PLUS,
    MINUS_MINUS,
    PLUS_EQUAL,
    MINUS_EQUAL,
    STAR_EQUAL,
    SLASH_EQUAL,
    PERCENT_EQUAL,
    HAT_EQUAL,
    QUESTION,
    QUESTION_QUESTION,
    QUESTION_QUESTION_EQUAL,
    QUESTION_DOT,
    COLON,
    ELLIPSIS,

    // Bitwise operators: & | ~ (exclusive or, or not before a value) << >>, and their
    // compound assignments.
    AMPERSAND,
    BAR,
    TILDE,
    LESS_LESS,
    GREATER_GREATER,
    AMPERSAND_EQUAL,
    BAR_EQUAL,
    LESS_LESS_EQUAL,
    GREATER_GREATER_EQUAL,

    // Literals.
    IDENTIFIER,
    STRING,
    NUMBER,

    /// <summary>
    /// The text of a string up to a "${": the start of an interpolated string, or the text
    /// between two interpolations. The string's last piece is an ordinary STRING token.
    /// </summary>
    INTERPOLATION,

    // Keywords.
    AND,
    CLASS,
    ELSE,
    FALSE,
    FUN,
    FOR,
    IF,
    NIL,
    OR,
    RETURN,
    BREAK,
    CONTINUE,
    SUPER,
    THIS,
    TRUE,
    VAR,
    WHILE,
    LAMBDA,
    IN,
    IS,
    TRY,
    CATCH,
    FINALLY,
    THROW,
    YIELD,
    MATCH,
    STATIC,
    IMPORT,

    EOF,
}
