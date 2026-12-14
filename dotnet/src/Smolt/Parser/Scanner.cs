using System.Globalization;
using System.Text;
using Smolt.Runtime;

namespace Smolt.Parser;

/// <param name="file">The full path of an imported file, stamped on its tokens; null for the main script.</param>
public class Scanner(string source, IReporter reporter, string? file = null)
{
    private static readonly Dictionary<string, TokenType> keywords = new()
    {
        { "and", TokenType.AND },
        { "class", TokenType.CLASS },
        { "else", TokenType.ELSE },
        { "false", TokenType.FALSE },
        { "for", TokenType.FOR },
        { "fun", TokenType.FUN },
        { "if", TokenType.IF },
        { "nil", TokenType.NIL },
        { "or", TokenType.OR },
        { "return", TokenType.RETURN },
        { "base", TokenType.SUPER },
        { "self", TokenType.THIS },
        { "true", TokenType.TRUE },
        { "let", TokenType.VAR },
        // A constant is declared as a variable is; the resolver refuses assigning it.
        { "const", TokenType.VAR },
        { "while", TokenType.WHILE },
        { "lambda", TokenType.LAMBDA },
        { "break", TokenType.BREAK },
        { "continue", TokenType.CONTINUE },
        { "in", TokenType.IN },
        { "is", TokenType.IS },
        { "try", TokenType.TRY },
        { "catch", TokenType.CATCH },
        { "finally", TokenType.FINALLY },
        { "throw", TokenType.THROW },
        { "match", TokenType.MATCH },
        { "static", TokenType.STATIC },
        { "import", TokenType.IMPORT },
    };

    /// <summary>The language's reserved words.</summary>
    public static IReadOnlyCollection<string> Keywords => keywords.Keys;

    private readonly List<Token> tokens = [];
    private readonly List<Comment> comments = [];

    /// <summary>The '//' comments seen by <see cref="ScanTokens"/>, in order.</summary>
    public IReadOnlyList<Comment> Comments => comments;

    // One entry per "${" still open, innermost last: how many '{' inside it are still open,
    // and the INTERPOLATION token that opened it, for reporting one never closed.
    private readonly List<(int Braces, Token Opening)> interpolations = [];

    private int start = 0;
    private int current = 0;
    private int line = 1;
    private int lineStart = 0;

    public List<Token> ScanTokens()
    {
        // A "#!" first line, as Unix runs a script with: kept as a comment, so the formatter
        // keeps it, but not one on its own line, so it never documents what follows.
        if (source.StartsWith("#!", StringComparison.Ordinal))
        {
            while (Peek() != '\n' && !IsAtEnd())
                Advance();
            comments.Add(new Comment(1, 1, source[..current].TrimEnd('\r'), false));
        }

        while (!IsAtEnd())
        {
            start = current;
            ScanToken();
        }

        if (interpolations.Count > 0)
        {
            Token opening = interpolations[0].Opening;
            reporter.Report(
                new Diagnostic(
                    DiagnosticKind.Syntax,
                    opening.Line,
                    opening.Column,
                    opening.Lexeme.Length,
                    "Expect '}' to end the string's ${...}."
                )
            );
        }

        tokens.Add(new Token(TokenType.EOF, "", null, line, current - lineStart + 1));
        return file == null ? tokens : tokens.Select(t => t with { File = file }).ToList();
    }

    private bool IsAtEnd() => current >= source.Length;

    private void ScanToken()
    {
        char c = Advance();
        switch (c)
        {
            case '[':
                AddToken(TokenType.LEFT_SQUARE);
                break;
            case ']':
                AddToken(TokenType.RIGHT_SQUARE);
                break;
            case '(':
                AddToken(TokenType.LEFT_PAREN);
                break;
            case ')':
                AddToken(TokenType.RIGHT_PAREN);
                break;
            case '{':
                if (interpolations.Count > 0)
                    interpolations[^1] = interpolations[^1] with
                    {
                        Braces = interpolations[^1].Braces + 1,
                    };
                AddToken(TokenType.LEFT_BRACE);
                break;
            case '}':
                if (interpolations is [.., { Braces: 0 }])
                {
                    // The end of a "${...}": the string carries on.
                    interpolations.RemoveAt(interpolations.Count - 1);
                    String(start, line, start - lineStart + 1);
                    break;
                }

                if (interpolations.Count > 0)
                    interpolations[^1] = interpolations[^1] with
                    {
                        Braces = interpolations[^1].Braces - 1,
                    };
                AddToken(TokenType.RIGHT_BRACE);
                break;
            case ',':
                AddToken(TokenType.COMMA);
                break;
            case '.':
                if (Peek() == '.' && PeekNext() == '.')
                {
                    Advance();
                    Advance();
                    AddToken(TokenType.ELLIPSIS);
                }
                else
                    AddToken(TokenType.DOT);
                break;
            case '^':
                AddToken(TokenType.HAT);
                break;
            case '%':
                AddToken(Match('=') ? TokenType.PERCENT_EQUAL : TokenType.PERCENT);
                break;
            case '-':
                AddToken(
                    Match('-') ? TokenType.MINUS_MINUS
                    : Match('=') ? TokenType.MINUS_EQUAL
                    : TokenType.MINUS
                );
                break;
            case '+':
                AddToken(
                    Match('+') ? TokenType.PLUS_PLUS
                    : Match('=') ? TokenType.PLUS_EQUAL
                    : TokenType.PLUS
                );
                break;
            case ';':
                AddToken(TokenType.SEMICOLON);
                break;
            case '*':
                AddToken(Match('=') ? TokenType.STAR_EQUAL : TokenType.STAR);
                break;
            case '?':
                // A number never starts with '.', so "?." is always optional chaining.
                AddToken(
                    Match('.') ? TokenType.QUESTION_DOT
                    : Match('?') ? TokenType.QUESTION_QUESTION
                    : TokenType.QUESTION
                );
                break;
            case ':':
                AddToken(TokenType.COLON);
                break;
            case '!':
                AddToken(Match('=') ? TokenType.BANG_EQUAL : TokenType.BANG);
                break;
            case '=':
                AddToken(
                    Match('=') ? TokenType.EQUAL_EQUAL
                    : Match('>') ? TokenType.ARROW
                    : TokenType.EQUAL
                );
                break;
            case '<':
                AddToken(Match('=') ? TokenType.LESS_EQUAL : TokenType.LESS);
                break;
            case '>':
                AddToken(Match('=') ? TokenType.GREATER_EQUAL : TokenType.GREATER);
                break;
            case '/':
                if (Match('/'))
                {
                    while (Peek() != '\n' && !IsAtEnd())
                        Advance();

                    bool ownLine = tokens.Count == 0 || tokens[^1].Line != line;
                    comments.Add(
                        new Comment(line, start - lineStart + 1, source[start..current], ownLine)
                    );
                }
                else
                {
                    AddToken(Match('=') ? TokenType.SLASH_EQUAL : TokenType.SLASH);
                }

                break;
            case ' ':
            case '\r':
            case '\t':
                break;
            case '\n':
                NewLine();
                break;
            case '"':
                String(start, line, start - lineStart + 1);
                break;
            case '|' when Match('>'):
                AddToken(TokenType.PIPE);
                break;
            default:
                if (IsDigit(c))
                {
                    Number();
                }
                else if (IsAlpha(c))
                {
                    Identifier();
                }
                else
                {
                    Error($"Unexpected character '{c}'.");
                }
                break;
        }
    }

    private void Identifier()
    {
        while (IsAlphanumeric(Peek()))
            Advance();

        string text = source.Substring(start, current - start);

        TokenType type = keywords.GetValueOrDefault(text, TokenType.IDENTIFIER);

        AddToken(type);
    }

    private void Number()
    {
        while (IsDigit(Peek()))
            Advance();

        if (Peek() == '.' && IsDigit(PeekNext()))
        {
            Advance();

            while (IsDigit(Peek()))
                Advance();
        }

        AddToken(TokenType.NUMBER, SmoltObject.ParseNumber(source.AsSpan(start, current - start))!);
    }

    private bool IsAlphanumeric(char c) => IsAlpha(c) || IsDigit(c);

    private static bool IsDigit(char c) => c is >= '0' and <= '9';

    private bool IsAlpha(char c)
    {
        return c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c == '_';
    }

    /// <summary>
    /// Scans string text up to its closing '"', or up to a "${" that starts an interpolation.
    /// Called after the opening '"', or after the '}' that ends an interpolation.
    /// </summary>
    /// <param name="pieceStart">Where this piece of the string starts: its '"' or the '}'.</param>
    private void String(int pieceStart, int startLine, int startColumn)
    {
        StringBuilder value = new();
        while (Peek() != '"' && !IsAtEnd())
        {
            if (Peek() == '$' && PeekNext() == '{')
            {
                Advance();
                Advance();
                Token piece = new(
                    TokenType.INTERPOLATION,
                    source[pieceStart..current],
                    new SmoltObject(value.ToString()),
                    startLine,
                    startColumn
                );
                tokens.Add(piece);
                interpolations.Add((0, piece));
                return;
            }

            char c = Advance();
            if (c == '\n')
                NewLine();

            if (c != '\\' || IsAtEnd())
            {
                value.Append(c);
                continue;
            }

            char escaped = Advance();
            switch (escaped)
            {
                case 'n':
                    value.Append('\n');
                    break;
                case 't':
                    value.Append('\t');
                    break;
                case 'r':
                    value.Append('\r');
                    break;
                case '"':
                    value.Append('"');
                    break;
                case '\\':
                    value.Append('\\');
                    break;
                case '$':
                    value.Append('$');
                    break;
                default:
                    if (escaped == '\n')
                        NewLine();

                    reporter.Report(
                        new Diagnostic(
                            DiagnosticKind.Syntax,
                            line,
                            current - 1 - lineStart,
                            2,
                            $"Unknown escape sequence '\\{escaped}'. Use \\n, \\t, \\r, \\\", \\\\ or \\$."
                        )
                    );
                    value.Append(escaped);
                    break;
            }
        }

        if (IsAtEnd())
        {
            reporter.Report(
                new Diagnostic(
                    DiagnosticKind.Syntax,
                    startLine,
                    startColumn,
                    1,
                    "Unterminated string."
                )
            );
            return;
        }

        Advance();

        string text = source[pieceStart..current];
        tokens.Add(
            new Token(
                TokenType.STRING,
                text,
                new SmoltObject(value.ToString()),
                startLine,
                startColumn
            )
        );
    }

    private char PeekNext()
    {
        if (current + 1 >= source.Length)
            return '\0';
        return source[current + 1];
    }

    private char Peek()
    {
        if (IsAtEnd())
            return '\0';
        return source[current];
    }

    private bool Match(char expected)
    {
        if (IsAtEnd())
            return false;
        if (source[current] != expected)
            return false;
        current++;
        return true;
    }

    private char Advance()
    {
        //if (IsAtEnd()) return '\0';
        return source[current++];
    }

    private void AddToken(TokenType type)
    {
        AddToken(type, null);
    }

    private void AddToken(TokenType type, SmoltObject? literal)
    {
        string text = source.Substring(start, current - start);
        tokens.Add(new Token(type, text, literal, line, start - lineStart + 1));
    }

    private void NewLine()
    {
        line++;
        lineStart = current;
    }

    private void Error(string message)
    {
        reporter.Report(
            new Diagnostic(
                DiagnosticKind.Syntax,
                line,
                start - lineStart + 1,
                current - start,
                message
            )
        );
    }
}
