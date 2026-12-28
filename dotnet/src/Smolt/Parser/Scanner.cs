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
        { "break", TokenType.BREAK },
        { "continue", TokenType.CONTINUE },
        { "in", TokenType.IN },
        { "is", TokenType.IS },
        { "try", TokenType.TRY },
        { "catch", TokenType.CATCH },
        { "finally", TokenType.FINALLY },
        { "throw", TokenType.THROW },
        { "yield", TokenType.YIELD },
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
            {
                // Power is "**"; "^" was its old spelling, so say what to write instead, and
                // read it as "**" so the rest of the line parses without more errors.
                bool assigns = Match('=');
                Error(
                    assigns
                        ? "'^=' isn't an operator; write '**=' for a power."
                        : "'^' isn't an operator; write '**' for a power."
                );
                AddToken(assigns ? TokenType.STAR_STAR_EQUAL : TokenType.STAR_STAR);
                break;
            }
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
                // "**" is power.
                if (Match('*'))
                    AddToken(Match('=') ? TokenType.STAR_STAR_EQUAL : TokenType.STAR_STAR);
                else
                    AddToken(Match('=') ? TokenType.STAR_EQUAL : TokenType.STAR);
                break;
            case '?':
                // A number never starts with '.', so "?." is always optional chaining.
                AddToken(
                    Match('.') ? TokenType.QUESTION_DOT
                    : Match('?')
                        ? Match('=') ? TokenType.QUESTION_QUESTION_EQUAL
                            : TokenType.QUESTION_QUESTION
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
                AddToken(
                    Match('=') ? TokenType.LESS_EQUAL
                    : Match('<')
                        ? Match('=') ? TokenType.LESS_LESS_EQUAL
                            : TokenType.LESS_LESS
                    : TokenType.LESS
                );
                break;
            case '>':
                AddToken(
                    Match('=') ? TokenType.GREATER_EQUAL
                    : Match('>')
                        ? Match('=') ? TokenType.GREATER_GREATER_EQUAL
                            : TokenType.GREATER_GREATER
                    : TokenType.GREATER
                );
                break;
            case '&':
                AddToken(Match('=') ? TokenType.AMPERSAND_EQUAL : TokenType.AMPERSAND);
                break;
            case '~':
                AddToken(TokenType.TILDE);
                break;
            case '/':
                if (Match('/'))
                {
                    while (Peek() != '\n' && !IsAtEnd())
                        Advance();

                    bool ownLine = IsLineStart();
                    comments.Add(
                        new Comment(line, start - lineStart + 1, source[start..current], ownLine)
                    );
                }
                else if (Match('*'))
                {
                    BlockComment();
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
            case '|':
                AddToken(
                    Match('>') ? TokenType.PIPE
                    : Match('=') ? TokenType.BAR_EQUAL
                    : TokenType.BAR
                );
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

        if (text == "r" && Peek() == '"')
        {
            RawString();
            return;
        }

        TokenType type = keywords.GetValueOrDefault(text, TokenType.IDENTIFIER);

        AddToken(type);
    }

    private void Number()
    {
        if (source[start] == '0' && Peek() is 'x' or 'X' or 'b' or 'B')
        {
            int radix = Peek() is 'x' or 'X' ? 16 : 2;
            if (DigitValue(PeekNext()) is int first && first < radix)
            {
                RadixNumber(radix);
                return;
            }
        }

        Digits();

        if (Peek() == '.' && IsDigit(PeekNext()))
        {
            Advance();
            Digits();
        }

        // An exponent: 1e3, 2.5E-3. Only when digits follow, so "2e" stays a number then a name.
        if (
            Peek() is 'e' or 'E'
            && (
                IsDigit(PeekNext())
                || PeekNext() is '+' or '-'
                    && current + 2 < source.Length
                    && IsDigit(source[current + 2])
            )
        )
        {
            Advance();
            if (Peek() is '+' or '-')
                Advance();
            Digits();
        }

        if (
            SmoltObject.ParseExactNumber(source[start..current].Replace("_", "")) is not { } number
            || !number.IsExact && double.IsInfinity(number.GetNumber())
        )
        {
            Error("The number is too big.");
            number = default;
        }
        AddToken(TokenType.NUMBER, number);
    }

    /// <summary>The rest of a run of digits, which a single '_' may separate: "1_000_000".</summary>
    private void Digits()
    {
        while (IsDigit(Peek()) || Peek() == '_' && IsDigit(PeekNext()))
            Advance();
    }

    /// <summary>"0xff" or "0b1010": a whole number in hexadecimal or binary, up to 64 bits.</summary>
    private void RadixNumber(int radix)
    {
        Advance(); // the x or b
        ulong value = 0;
        bool tooBig = false;
        char? wrong = null;
        while (IsAlphanumeric(Peek()))
        {
            char c = Advance();
            if (c == '_' && DigitValue(Peek()) < radix)
                continue;
            if (DigitValue(c) is not int digit || digit >= radix)
            {
                wrong ??= c;
                continue;
            }

            if (value > (ulong.MaxValue - (ulong)digit) / (ulong)radix)
                tooBig = true;
            value = unchecked(value * (ulong)radix + (ulong)digit);
        }

        if (wrong is char bad)
            Error(
                radix == 16
                    ? $"'{bad}' isn't a hexadecimal digit."
                    : $"'{bad}' isn't a binary digit: use 0 or 1."
            );
        else if (tooBig)
            Error("The number is too big: write it with at most 64 bits.");
        AddToken(TokenType.NUMBER, new SmoltObject((decimal)value));
    }

    private static int? DigitValue(char c) =>
        c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'f' => c - 'a' + 10,
            >= 'A' and <= 'F' => c - 'A' + 10,
            _ => null,
        };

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
                case 'u':
                    UnicodeEscape(value);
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
                            $"Unknown escape sequence '\\{escaped}'. Use \\n, \\t, \\r, \\\", \\\\, \\$ or \\u{{...}}."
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

    /// <summary>
    /// The character a "\u" names, after the 'u': four hexadecimal digits, "\u00e9", or up to six
    /// in braces, "\u{1F600}", which reach every character.
    /// </summary>
    private void UnicodeEscape(StringBuilder value)
    {
        int from = current;
        int code = 0;
        bool valid;
        if (Match('{'))
        {
            while (DigitValue(Peek()) is int digit && current - from <= 6)
            {
                code = code * 16 + digit;
                Advance();
            }
            valid = current > from + 1 && Match('}') && Rune.IsValid(code);
            if (valid)
                value.Append(char.ConvertFromUtf32(code));
        }
        else
        {
            while (DigitValue(Peek()) is int digit && current - from < 4)
            {
                code = code * 16 + digit;
                Advance();
            }
            valid = current == from + 4;
            if (valid)
                value.Append((char)code);
        }

        if (!valid)
            reporter.Report(
                new Diagnostic(
                    DiagnosticKind.Syntax,
                    line,
                    from - 1 - lineStart,
                    current - from + 2,
                    "'\\u' needs a character's number: four hexadecimal digits, as \\u00e9, or up to six in braces, as \\u{1F600}."
                )
            );
    }

    /// <summary>
    /// r"..." after the r: text taken as written, with no escapes and no interpolation, so a
    /// backslash is a backslash (for regular expressions and Windows paths). It may span lines
    /// and can't hold a '"'.
    /// </summary>
    private void RawString()
    {
        int startLine = line;
        int startColumn = start - lineStart + 1;
        Advance(); // the opening quote
        int textStart = current;
        while (Peek() != '"' && !IsAtEnd())
        {
            if (Advance() == '\n')
                NewLine();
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

        string value = source[textStart..current];
        Advance();
        tokens.Add(
            new Token(
                TokenType.STRING,
                source[start..current],
                new SmoltObject(value),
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

    /// <summary>A '/* ... */' comment, which may span lines and doesn't nest.</summary>
    private void BlockComment()
    {
        int startLine = line,
            startColumn = start - lineStart + 1;
        bool ownLine = IsLineStart();
        while (!IsAtEnd() && !(Peek() == '*' && PeekNext() == '/'))
        {
            if (Advance() == '\n')
                NewLine();
        }

        if (IsAtEnd())
        {
            reporter.Report(
                new Diagnostic(
                    DiagnosticKind.Syntax,
                    startLine,
                    startColumn,
                    2,
                    "Unterminated comment."
                )
            );
            return;
        }

        current += 2;
        comments.Add(new Comment(startLine, startColumn, source[start..current], ownLine));
    }

    /// <summary>Whether nothing but whitespace comes before the current lexeme on its line.</summary>
    private bool IsLineStart() =>
        (tokens.Count == 0 || tokens[^1].Line != line)
        && (comments.Count == 0 || comments[^1].EndLine != line);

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
