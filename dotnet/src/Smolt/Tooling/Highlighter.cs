using Smolt.Parser;

namespace Smolt.Tooling;

/// <summary>What a piece of highlighted source is, for choosing its colour.</summary>
public enum HighlightKind
{
    Keyword,

    /// <summary>self and base.</summary>
    Self,

    /// <summary>true, false and nil.</summary>
    Constant,
    String,

    /// <summary>The "${" and "}" around the code in an interpolated string.</summary>
    Interpolation,
    Number,
    Comment,

    /// <summary>A name being called, or declared after fun.</summary>
    Function,

    /// <summary>A name starting with a capital letter: a class, module or enum, by convention.</summary>
    Type,
    Operator,
}

/// <summary>A piece of source to colour: its offset and length in UTF-16 units.</summary>
public readonly record struct HighlightSpan(int Start, int Length, HighlightKind Kind);

/// <summary>
/// Colours Smolt source from its tokens alone, with no parse, so it works on code being typed:
/// an unclosed string or comment runs to the end. Names other than calls, declarations and
/// capitalised ones aren't coloured. The command line's REPL colours what is typed with it.
/// </summary>
public static class Highlighter
{
    private static readonly HashSet<TokenType> Constants =
    [
        TokenType.TRUE,
        TokenType.FALSE,
        TokenType.NIL,
    ];

    /// <summary>The spans of <paramref name="source"/> to colour, in order, not overlapping.</summary>
    public static IReadOnlyList<HighlightSpan> Highlight(string source)
    {
        SmoltLang.DiagnosticCollector problems = new();
        Scanner scanner = new(source, problems);
        List<Token> tokens = scanner.ScanTokens();

        List<int> lineStarts = [0];
        for (int i = 0; i < source.Length; i++)
        {
            if (source[i] == '\n')
                lineStarts.Add(i + 1);
        }
        int OffsetOf(int line, int column) =>
            line < 1 || line > lineStarts.Count
                ? 0
                : lineStarts[line - 1] + Math.Max(column - 1, 0);

        List<HighlightSpan> spans = [];
        for (int i = 0; i < tokens.Count; i++)
        {
            Token token = tokens[i];
            if (token.Type == TokenType.EOF || token.Lexeme.Length == 0)
                continue;

            int start = OffsetOf(token.Line, token.Column);
            if (token.Type is TokenType.STRING or TokenType.INTERPOLATION)
            {
                AddString(spans, token, start);
                continue;
            }

            HighlightKind? kind = KindOf(tokens, i);
            if (kind != null)
                spans.Add(new HighlightSpan(start, token.Lexeme.Length, kind.Value));
        }

        foreach (Comment comment in scanner.Comments)
        {
            spans.Add(
                new HighlightSpan(
                    OffsetOf(comment.Line, comment.Column),
                    comment.Text.Length,
                    HighlightKind.Comment
                )
            );
        }

        // What hasn't been closed yet runs to the end, as it does while it is being typed.
        foreach (Diagnostic problem in problems.Diagnostics)
        {
            HighlightKind? rest = problem.Message switch
            {
                "Unterminated string." => HighlightKind.String,
                "Unterminated comment." => HighlightKind.Comment,
                _ => null,
            };
            if (rest == null)
                continue;
            int start = OffsetOf(problem.Line, problem.Column);
            if (start < source.Length)
                spans.Add(new HighlightSpan(start, source.Length - start, rest.Value));
        }

        spans.Sort((a, b) => a.Start.CompareTo(b.Start));
        return Clipped(spans, source.Length);
    }

    /// <summary>
    /// A string, or a piece of an interpolated one, with its "${" (at the end) and "}" (at the
    /// start, after an interpolation) told apart from the text.
    /// </summary>
    private static void AddString(List<HighlightSpan> spans, Token token, int start)
    {
        int length = token.Lexeme.Length;
        if (token.Lexeme.StartsWith('}'))
        {
            spans.Add(new HighlightSpan(start, 1, HighlightKind.Interpolation));
            start++;
            length--;
        }

        bool opens = token.Type == TokenType.INTERPOLATION && token.Lexeme.EndsWith("${");
        if (opens)
            length -= 2;
        if (length > 0)
            spans.Add(new HighlightSpan(start, length, HighlightKind.String));
        if (opens)
            spans.Add(new HighlightSpan(start + length, 2, HighlightKind.Interpolation));
    }

    private static HighlightKind? KindOf(List<Token> tokens, int i)
    {
        Token token = tokens[i];
        TokenType next = i + 1 < tokens.Count ? tokens[i + 1].Type : TokenType.EOF;
        TokenType previous = i > 0 ? tokens[i - 1].Type : TokenType.EOF;

        if (Constants.Contains(token.Type))
            return HighlightKind.Constant;
        if (token.Type is TokenType.THIS or TokenType.SUPER)
            return HighlightKind.Self;
        if (token.Type == TokenType.NUMBER)
            return HighlightKind.Number;
        if (token.Type != TokenType.IDENTIFIER)
        {
            if (Scanner.Keywords.Contains(token.Lexeme))
                return HighlightKind.Keyword;
            return char.IsLetter(token.Lexeme[0]) || IsBracket(token.Type)
                ? null
                : HighlightKind.Operator;
        }

        if (IsContextualKeyword(tokens, i, previous, next))
            return HighlightKind.Keyword;
        if (char.IsUpper(token.Lexeme[0]))
            return HighlightKind.Type;
        if (next == TokenType.LEFT_PAREN || previous == TokenType.FUN)
            return HighlightKind.Function;
        return null;
    }

    /// <summary>Words that are keywords only where they are used as such: enum, trait, data, using, set, as, with and dotnet.</summary>
    private static bool IsContextualKeyword(
        List<Token> tokens,
        int i,
        TokenType previous,
        TokenType next
    ) =>
        tokens[i].Lexeme switch
        {
            "enum" or "trait" => next == TokenType.IDENTIFIER,
            "data" => next == TokenType.CLASS,
            "using" => next == TokenType.LEFT_PAREN
                && i + 2 < tokens.Count
                && tokens[i + 2].Type == TokenType.VAR,
            "set" => next == TokenType.IDENTIFIER
                && i + 2 < tokens.Count
                && tokens[i + 2].Type == TokenType.LEFT_PAREN,
            "as" => previous == TokenType.STRING && next == TokenType.IDENTIFIER,
            "with" => previous == TokenType.IDENTIFIER && next == TokenType.IDENTIFIER,
            "dotnet" => previous == TokenType.IMPORT,
            _ => false,
        };

    private static bool IsBracket(TokenType type) =>
        type
            is TokenType.LEFT_PAREN
                or TokenType.RIGHT_PAREN
                or TokenType.LEFT_SQUARE
                or TokenType.RIGHT_SQUARE
                or TokenType.LEFT_BRACE
                or TokenType.RIGHT_BRACE
                or TokenType.COMMA
                or TokenType.SEMICOLON
                or TokenType.DOT;

    /// <summary>The spans with any overlap cut from the later one, and none past the end.</summary>
    private static List<HighlightSpan> Clipped(List<HighlightSpan> spans, int length)
    {
        List<HighlightSpan> clipped = [];
        int reached = 0;
        foreach (HighlightSpan span in spans)
        {
            int start = Math.Max(span.Start, reached),
                end = Math.Min(span.Start + span.Length, length);
            if (end <= start)
                continue;
            clipped.Add(span with { Start = start, Length = end - start });
            reached = end;
        }
        return clipped;
    }
}
