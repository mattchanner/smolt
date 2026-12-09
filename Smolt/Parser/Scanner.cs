using System.Text;
﻿using System.Globalization;

using Smolt.Runtime;

namespace Smolt.Parser;

public class Scanner(string source, IReporter reporter)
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
        { "print", TokenType.PRINT },
        { "return", TokenType.RETURN },
        { "base", TokenType.SUPER },
        { "self", TokenType.THIS },
        { "true", TokenType.TRUE },
        { "let", TokenType.VAR },
        { "while", TokenType.WHILE },
        { "lambda", TokenType.LAMBDA },
        { "break", TokenType.BREAK },
        { "continue", TokenType.CONTINUE }
    };

    /// <summary>The language's reserved words.</summary>
    public static IReadOnlyCollection<string> Keywords => keywords.Keys;

    private readonly List<Token> tokens = [];
    private readonly List<Comment> comments = [];

    /// <summary>The '//' comments seen by <see cref="ScanTokens"/>, in order.</summary>
    public IReadOnlyList<Comment> Comments => comments;

    private int start = 0;
    private int current = 0;
    private int line = 1;
    private int lineStart = 0;

    public List<Token> ScanTokens()
    {
        while (!IsAtEnd())
        {
            start = current;
            ScanToken();
        }

        tokens.Add(new Token(TokenType.EOF, "", null, line, current - lineStart + 1));
        return tokens;
    }

    private bool IsAtEnd() => current >= source.Length;

    private void ScanToken()
    {
        char c = Advance();
        switch (c)
        {
            case '[':
                AddToken(TokenType.LEFT_SQUARE); break;
            case ']':
                AddToken(TokenType.RIGHT_SQUARE); break;
            case '(':
                AddToken(TokenType.LEFT_PAREN); break;
            case ')':
                AddToken(TokenType.RIGHT_PAREN); break;
            case '{':
                AddToken(TokenType.LEFT_BRACE); break;
            case '}':
                AddToken(TokenType.RIGHT_BRACE); break;
            case ',':
                AddToken(TokenType.COMMA); break;
            case '.':
                AddToken(TokenType.DOT); break;
            case '^':
                AddToken(TokenType.HAT); break;
            case '%':
                AddToken(TokenType.PERCENT); break;
            case '-':
                AddToken(Match('-') ? TokenType.MINUS_MINUS : TokenType.MINUS); break;
            case '+':
                AddToken(Match('+') ? TokenType.PLUS_PLUS : TokenType.PLUS); break;
            case ';':
                AddToken(TokenType.SEMICOLON); break;
            case '*':
                AddToken(TokenType.STAR); break;
            case '!':
                AddToken(Match('=') ? TokenType.BANG_EQUAL : TokenType.BANG);
                break;
            case '=':
                AddToken(Match('=') ? TokenType.EQUAL_EQUAL : Match('>') ? TokenType.ARROW : TokenType.EQUAL);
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
                    comments.Add(new Comment(line, start - lineStart + 1, source[start..current], ownLine));
                }
                else
                {
                    AddToken(TokenType.SLASH);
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
                String();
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

        AddToken(
            TokenType.NUMBER,
            new SmoltObject(double.Parse(source.AsSpan(start, current - start), CultureInfo.InvariantCulture)));
    }

    private bool IsAlphanumeric(char c) => IsAlpha(c) || IsDigit(c);

    private static bool IsDigit(char c) => c is >= '0' and <= '9';

    private bool IsAlpha(char c)
    {
        return c >= 'a' && c <= 'z'
            || c >= 'A' && c <= 'Z'
            || c == '_';
    }

    private void String()
    {
        int startLine = line;
        int startColumn = start - lineStart + 1;
        StringBuilder value = new();
        while (Peek() != '"' && !IsAtEnd())
        {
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
                case 'n': value.Append('\n'); break;
                case 't': value.Append('\t'); break;
                case 'r': value.Append('\r'); break;
                case '"': value.Append('"'); break;
                case '\\': value.Append('\\'); break;
                default:
                    if (escaped == '\n')
                        NewLine();

                    reporter.Report(new Diagnostic(DiagnosticKind.Syntax, line, current - 1 - lineStart, 2,
                        $"Unknown escape sequence '\\{escaped}'. Use \\n, \\t, \\r, \\\" or \\\\."));
                    value.Append(escaped);
                    break;
            }
        }

        if (IsAtEnd())
        {
            reporter.Report(new Diagnostic(
                DiagnosticKind.Syntax, startLine, startColumn, 1, "Unterminated string."));
            return;
        }

        Advance();

        string text = source.Substring(start, current - start);
        tokens.Add(new Token(TokenType.STRING, text, new SmoltObject(value.ToString()), startLine, startColumn));
    }

    private char PeekNext()
    {
        if (current + 1 >= source.Length) return '\0';
        return source[current + 1];
    }

    private char Peek()
    {
        if (IsAtEnd()) return '\0';
        return source[current];
    }

    private bool Match(char expected)
    {
        if (IsAtEnd()) return false;
        if (source[current] != expected) return false;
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
        reporter.Report(new Diagnostic(
            DiagnosticKind.Syntax, line, start - lineStart + 1, current - start, message));
    }
}