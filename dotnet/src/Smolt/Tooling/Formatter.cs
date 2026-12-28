using System.Text;
using Smolt.Parser;

namespace Smolt.Tooling;

/// <summary>
/// Lays a script out in the house style: four spaces for each level, one space around
/// operators and after commas and keywords, no trailing spaces, at most one blank line in a
/// row and a line break at the end. It works from the tokens and keeps the author's line breaks,
/// every comment and every string as written. A script with syntax errors comes back unchanged,
/// and so does one whose tokens the result wouldn't keep.
/// </summary>
public static class Formatter
{
    public const int IndentSize = 4;

    /// <summary>The script laid out in the house style, or unchanged if it has syntax errors.</summary>
    public static string Format(string source) => TryFormat(source) ?? source;

    /// <summary>
    /// The script laid out in the house style; null if it has syntax errors, or if the layout
    /// would scan differently (a fault in the formatter, never in the script).
    /// </summary>
    public static string? TryFormat(string source)
    {
        if (source.Length == 0)
            return source;

        AnalysisResult analysis = SmoltLang.Analyze(source);
        if (analysis.Diagnostics.Any(d => d.Kind == DiagnosticKind.Syntax && !d.IsWarning))
            return null;

        string formatted = LayOut(source, analysis);
        return SameTokens(source, formatted) ? formatted : null;
    }

    /// <summary>The layout alone, without the check that it keeps the tokens: for tests.</summary>
    internal static string LayOut(string source, AnalysisResult analysis) =>
        new Layout(source, analysis.Tokens, analysis.Comments).Write();

    /// <summary>Whether formatting would change the script.</summary>
    public static bool IsFormatted(string source) => Format(source) == source;

    // ---- Checking the result ----

    internal static bool SameTokens(string before, string after)
    {
        var (beforeTokens, beforeComments) = Scan(before);
        var (afterTokens, afterComments) = Scan(after);

        return beforeTokens
                .Select(t => (t.Type, t.Lexeme))
                .SequenceEqual(afterTokens.Select(t => (t.Type, t.Lexeme)))
            && beforeComments
                .Select(c => c.Text.TrimEnd())
                .SequenceEqual(afterComments.Select(c => c.Text.TrimEnd()));
    }

    private static (List<Token> Tokens, IReadOnlyList<Comment> Comments) Scan(string source)
    {
        Scanner scanner = new(source.Replace("\r\n", "\n"), new SmoltLang.DiagnosticCollector());
        return (scanner.ScanTokens(), scanner.Comments);
    }

    // ---- Laying out ----

    /// <summary>
    /// A token, a whole string with its interpolations (copied as written), or a comment, with
    /// where it is in the source.
    /// </summary>
    private sealed record Piece(TokenType Type, int Start, int End, bool IsComment = false)
    {
        /// <summary>For a bracket or a string, the token itself; null for a comment.</summary>
        public Token? Token { get; init; }
    }

    // One open bracket: whether it sets the indent of the lines inside it, and the indent of
    // the line it opened on.
    private sealed class Bracket(TokenType type, int lineIndent, bool control)
    {
        public TokenType Type { get; } = type;
        public int LineIndent { get; } = lineIndent;
        public bool Counts { get; set; }

        /// <summary>The '(' of if, while or for, after which a statement on the next line is indented.</summary>
        public bool Control { get; } = control;
    }

    private sealed class Layout
    {
        private readonly string source;
        private readonly string newline;
        private readonly List<Piece> pieces;

        private readonly StringBuilder output = new();
        private readonly List<Bracket> brackets = [new(TokenType.EOF, -1, false) { Counts = true }];

        // The line being written: its indent, the brackets opened on it, and what it ended with.
        private int lineIndent;
        private int statementIndent;
        private readonly List<Bracket> openedOnLine = [];
        private Piece? lastCodeOnLine;
        private bool lastClosedControl;

        // Whether the last line with code on it ended with if (...), while (...), for (...) or
        // else, so a statement on the next is indented; and that line's indent.
        private bool lastLineWasControl;
        private int lastLineIndent;

        public Layout(string source, IReadOnlyList<Token> tokens, IReadOnlyList<Comment> comments)
        {
            this.source = source;
            newline = source.Contains("\r\n") ? "\r\n" : "\n";
            pieces = Pieces(source, tokens, comments);
            hintAngles = HintAngles();
        }

        // The pieces that are the '<' and '>' (or ">>") of a hint's types, as in "list<Order>",
        // which have no spaces around them.
        private readonly HashSet<int> hintAngles;

        /// <summary>
        /// Finds each '&lt;' after list, set, map or generator whose matching '&gt;' follows with
        /// only a hint's tokens between, and records it, the '&gt;'s and any '&lt;' inside.
        /// </summary>
        private HashSet<int> HintAngles()
        {
            HashSet<int> angles = [];
            for (int i = 1; i < pieces.Count; i++)
            {
                if (
                    pieces[i].Type != TokenType.LESS
                    || angles.Contains(i)
                    || pieces[i - 1].Type != TokenType.IDENTIFIER
                    || Ast.TypeHint.ArgumentCount(TextOf(pieces[i - 1])) == 0
                )
                    continue;

                List<int> found = [i];
                int depth = 1,
                    functions = 0;
                for (int j = i + 1; j < pieces.Count && depth > 0; j++)
                {
                    TokenType type = pieces[j].Type;
                    if (type is TokenType.LESS or TokenType.GREATER or TokenType.GREATER_GREATER)
                    {
                        found.Add(j);
                        depth += type switch
                        {
                            TokenType.LESS => 1,
                            TokenType.GREATER => -1,
                            _ => -2,
                        };
                    }
                    // "function(number): string" as one of the types.
                    else if (type == TokenType.LEFT_PAREN && TextOf(pieces[j - 1]) == "function")
                        functions++;
                    else if (type == TokenType.RIGHT_PAREN && functions > 0)
                        functions--;
                    else if (type == TokenType.COLON && pieces[j - 1].Type == TokenType.RIGHT_PAREN)
                        continue;
                    else if (
                        type
                        is not (
                            TokenType.IDENTIFIER
                            or TokenType.NIL
                            or TokenType.DOT
                            or TokenType.COMMA
                            or TokenType.BAR
                        )
                    )
                        break;
                }

                if (depth == 0)
                    angles.UnionWith(found);
            }

            return angles;
        }

        private string TextOf(Piece piece) => source[piece.Start..piece.End];

        public string Write()
        {
            Piece? previous = null;
            Piece? previousCode = null;

            for (int i = 0; i < pieces.Count; i++)
            {
                Piece piece = pieces[i];
                int breaks = previous == null ? 0 : LineBreaks(previous.End, piece.Start);

                if (previous == null)
                {
                    StartLine(piece, i, previousCode: null);
                }
                else if (breaks > 0)
                {
                    EndLine();
                    // One blank line at most, and none just inside a bracket.
                    if (
                        breaks > 1
                        && !(!piece.IsComment && IsCloser(piece.Type))
                        && !(!previous.IsComment && IsOpener(previous.Type))
                    )
                        output.Append(newline);
                    StartLine(piece, i, previousCode);
                }
                else if (
                    piece.IsComment
                    || previous.Type == TokenType.COMMA && KeepsColumn(previous, piece)
                )
                {
                    // Comments and items lined up in columns keep the spaces before them.
                    string gap = source[previous.End..piece.Start];
                    output.Append(gap.Length > 0 && gap.All(c => c == ' ') ? gap : " ");
                }
                else if (Space(previousCode!, piece, i))
                {
                    output.Append(' ');
                }

                output.Append(source, piece.Start, piece.End - piece.Start);

                if (!piece.IsComment)
                {
                    Track(piece, i);
                    previousCode = piece;
                    lastCodeOnLine = piece;
                }

                previous = piece;
            }

            EndLine();
            return output.ToString().TrimEnd('\r', '\n') + newline;
        }

        // ---- Lines ----

        private void StartLine(Piece first, int index, Piece? previousCode)
        {
            // The closers this line starts with close their brackets before it is indented.
            int closers = 0;
            for (
                int i = index;
                i < pieces.Count
                    && !pieces[i].IsComment
                    && IsCloser(pieces[i].Type)
                    && (i == index || LineBreaks(pieces[i - 1].End, pieces[i].Start) == 0);
                i++
            )
                closers++;

            int bracketIndent = 0;
            Bracket? closed = brackets
                .Skip(Math.Max(1, brackets.Count - closers))
                .FirstOrDefault(b => b.Counts);
            if (closed != null)
            {
                bracketIndent = closed.LineIndent;
            }
            else
            {
                Bracket inner = brackets
                    .Take(brackets.Count - Math.Min(closers, brackets.Count - 1))
                    .Last(b => b.Counts);
                bracketIndent = inner.LineIndent + 1;
            }

            bool continues =
                previousCode != null
                && closers == 0
                && (EndsExpression(previousCode) || StartsContinuation(first, index));
            bool controlled =
                closers == 0 && first.Type != TokenType.LEFT_BRACE && lastLineWasControl;

            if (controlled)
                lineIndent = lastLineIndent + 1;
            else if (continues)
                lineIndent = Math.Max(bracketIndent, statementIndent) + 1;
            else
                lineIndent = bracketIndent;

            if (!continues)
                statementIndent = lineIndent;

            output.Append(' ', lineIndent * IndentSize);
            lastCodeOnLine = null;
        }

        private void EndLine()
        {
            // Of the brackets this line opened and left open, the outermost indents the lines inside.
            Bracket? first = openedOnLine.FirstOrDefault(brackets.Contains);
            if (first != null)
                first.Counts = true;
            openedOnLine.Clear();

            // A line with only a comment on it leaves these as the line before set them.
            if (lastCodeOnLine != null)
            {
                lastLineWasControl =
                    lastCodeOnLine.Type == TokenType.ELSE
                    || lastCodeOnLine.Type == TokenType.RIGHT_PAREN && lastClosedControl;
                lastLineIndent = lineIndent;
            }

            // Drop the spaces after the last piece, if the line ended with any.
            int end = output.Length;
            while (end > 0 && output[end - 1] is ' ' or '\t')
                end--;
            output.Length = end;
            output.Append(newline);
            lastClosedControl = false;
        }

        // More than one space after a comma keeps a table's columns lined up: when the line above
        // or below spaces its items out too, or has something starting in the same column.
        private bool KeepsColumn(Piece comma, Piece next)
        {
            if (next.Start - comma.End < 2 || !source[comma.End..next.Start].All(c => c == ' '))
                return false;

            // The comma's line runs from lineStart to lineEnd, its '\n'.
            int lineStart = comma.Start == 0 ? 0 : source.LastIndexOf('\n', comma.Start - 1) + 1;
            int lineEnd = source.IndexOf('\n', comma.Start) is var end and >= 0
                ? end
                : source.Length;

            string above =
                lineStart == 0
                    ? ""
                    : source[
                        (lineStart - 1 == 0 ? 0 : source.LastIndexOf('\n', lineStart - 2) + 1)..(
                            lineStart - 1
                        )
                    ];
            string below =
                lineEnd >= source.Length
                    ? ""
                    : source[
                        (lineEnd + 1)..(
                            source.IndexOf('\n', lineEnd + 1) is var e and >= 0 ? e : source.Length
                        )
                    ];
            int column = next.Start - lineStart;
            return SpacedOut(above)
                || SpacedOut(below)
                || StartsAt(above, column)
                || StartsAt(below, column);
        }

        // Whether something on the line starts at this column, after a space.
        private static bool StartsAt(string line, int column) =>
            column > 0 && column < line.Length && line[column] != ' ' && line[column - 1] == ' ';

        private static bool SpacedOut(string line) =>
            line.Contains(",  ") && System.Text.RegularExpressions.Regex.IsMatch(line, ",  +\\S");

        // ---- Brackets ----

        private void Track(Piece piece, int index)
        {
            lastClosedControl = false;
            if (IsOpener(piece.Type))
            {
                bool control =
                    piece.Type == TokenType.LEFT_PAREN
                    && CodeBefore(index) is >= 0 and var before
                    && pieces[before].Type is TokenType.IF or TokenType.WHILE or TokenType.FOR;
                Bracket opened = new(piece.Type, lineIndent, control);
                brackets.Add(opened);
                openedOnLine.Add(opened);
            }
            else if (IsCloser(piece.Type) && brackets.Count > 1)
            {
                lastClosedControl = brackets[^1].Control;
                brackets.RemoveAt(brackets.Count - 1);
            }
        }

        /// <summary>The index of the last token before this one, skipping comments; -1 if none.</summary>
        private int CodeBefore(int index)
        {
            int i = index - 1;
            while (i >= 0 && pieces[i].IsComment)
                i--;
            return i;
        }

        /// <summary>The index of the first token after this one, skipping comments; null if none.</summary>
        private int? NextCode(int index)
        {
            int i = index + 1;
            while (i < pieces.Count && pieces[i].IsComment)
                i++;
            return i < pieces.Count ? i : null;
        }

        // ---- Spaces ----

        private bool Space(Piece before, Piece after, int index)
        {
            TokenType b = before.Type,
                a = after.Type;

            // "list<Order>", "map<string, list<number>>".
            if (hintAngles.Contains(index) || b == TokenType.LESS && hintAngles.Contains(index - 1))
                return false;

            if (
                a
                is TokenType.RIGHT_PAREN
                    or TokenType.RIGHT_SQUARE
                    or TokenType.COMMA
                    or TokenType.DOT
                    or TokenType.QUESTION_DOT
                    or TokenType.SEMICOLON
            )
                return false;
            if (a == TokenType.RIGHT_BRACE)
                return b != TokenType.LEFT_BRACE;
            if (
                b
                is TokenType.LEFT_PAREN
                    or TokenType.LEFT_SQUARE
                    or TokenType.DOT
                    or TokenType.QUESTION_DOT
                    or TokenType.ELLIPSIS
                    or TokenType.BANG
            )
                return false;
            if (b is TokenType.LEFT_BRACE or TokenType.COMMA or TokenType.SEMICOLON)
                return true;

            if (a == TokenType.COLON)
                return IsTernaryColon(index);
            if (b == TokenType.COLON)
                return true;

            // Prefix -x, ~x and ++x hold on to their operand; postfix x++ to what it follows.
            int op = CodeBefore(index);
            if (b is TokenType.MINUS or TokenType.PLUS or TokenType.TILDE && IsPrefix(op))
                return false;
            if (b is TokenType.PLUS_PLUS or TokenType.MINUS_MINUS)
                return !IsPrefix(op);
            if (a is TokenType.PLUS_PLUS or TokenType.MINUS_MINUS)
                return IsPrefix(index);

            // "using (let": a statement like if (, not a call of something named using.
            if (
                a == TokenType.LEFT_PAREN
                && before.Token is { Lexeme: "using" }
                && NextCode(index) is { } inside
                && pieces[inside].Type == TokenType.VAR
            )
                return true;

            // "for (let x in xs) [x, x]" in a list: what follows an if's or for's ')' isn't a call or index.
            if (b == TokenType.RIGHT_PAREN && lastClosedControl)
                return true;

            // A call or an index holds on to what it calls; if (, [1, 2] and the like don't.
            if (a is TokenType.LEFT_PAREN or TokenType.LEFT_SQUARE)
                return !IsOperand(b);

            return true;
        }

        // Whether the COLON at this index answers a '?': counted again from the start of its bracket.
        private bool IsTernaryColon(int index)
        {
            // Back to the start of the item the colon is in: its bracket, or the comma before it.
            int start = index - 1,
                depth = 0;
            for (; start >= 0; start--)
            {
                TokenType type = pieces[start].Type;
                if (pieces[start].IsComment)
                    continue;
                if (IsCloser(type))
                    depth++;
                else if (IsOpener(type) && depth > 0)
                    depth--;
                else if (IsOpener(type) || depth == 0 && type == TokenType.COMMA)
                    break;
            }

            // Then forward: a colon with a '?' waiting answers it; any other is a key's or a hint's.
            int waiting = 0;
            depth = 0;
            for (int i = start + 1; i < index; i++)
            {
                TokenType type = pieces[i].Type;
                if (pieces[i].IsComment)
                    continue;
                if (IsOpener(type))
                    depth++;
                else if (IsCloser(type))
                    depth--;
                else if (depth == 0 && type == TokenType.QUESTION)
                    waiting++;
                else if (depth == 0 && type == TokenType.COLON && waiting > 0)
                    waiting--;
            }

            return waiting > 0;
        }

        // Whether the operator at this index is a prefix one: nothing that ends a value comes
        // before it on its line.
        private bool IsPrefix(int index)
        {
            int before = CodeBefore(index);
            if (before < 0 || LineBreaks(pieces[before].End, pieces[index].Start) > 0)
                return true;

            // x++ - 1: a postfix ++ ends a value.
            return pieces[before].Type is not (TokenType.PLUS_PLUS or TokenType.MINUS_MINUS)
                && !IsOperand(pieces[before].Type);
        }

        private static bool IsOperand(TokenType type) =>
            type
                is TokenType.IDENTIFIER
                    or TokenType.NUMBER
                    or TokenType.STRING
                    or TokenType.RIGHT_PAREN
                    or TokenType.RIGHT_SQUARE
                    or TokenType.RIGHT_BRACE
                    or TokenType.THIS
                    or TokenType.SUPER
                    or TokenType.TRUE
                    or TokenType.FALSE
                    or TokenType.NIL;

        // ---- Continuations ----

        private bool EndsExpression(Piece last) =>
            last.Type
                is TokenType.PLUS
                    or TokenType.MINUS
                    or TokenType.STAR
                    or TokenType.SLASH
                    or TokenType.PERCENT
                    or TokenType.STAR_STAR
                    or TokenType.AMPERSAND
                    or TokenType.BAR
                    or TokenType.TILDE
                    or TokenType.LESS_LESS
                    or TokenType.GREATER_GREATER
                    or TokenType.AND
                    or TokenType.OR
                    or TokenType.EQUAL
                    or TokenType.EQUAL_EQUAL
                    or TokenType.BANG_EQUAL
                    or TokenType.GREATER
                    or TokenType.GREATER_EQUAL
                    or TokenType.LESS
                    or TokenType.LESS_EQUAL
                    or TokenType.PLUS_EQUAL
                    or TokenType.MINUS_EQUAL
                    or TokenType.STAR_EQUAL
                    or TokenType.SLASH_EQUAL
                    or TokenType.PERCENT_EQUAL
                    or TokenType.STAR_STAR_EQUAL
                    or TokenType.QUESTION_QUESTION_EQUAL
                    or TokenType.AMPERSAND_EQUAL
                    or TokenType.BAR_EQUAL
                    or TokenType.LESS_LESS_EQUAL
                    or TokenType.GREATER_GREATER_EQUAL
                    or TokenType.QUESTION
                    or TokenType.QUESTION_QUESTION
                    or TokenType.PIPE
                    or TokenType.ARROW
                    or TokenType.IN
                    or TokenType.IS
            || last.Type == TokenType.COLON && IsTernaryColon(pieces.IndexOf(last));

        // A line starting with one of these carries on the line before: a ternary's ': else' too,
        // but not a map key's or a hint's colon.
        private bool StartsContinuation(Piece first, int index) =>
            !first.IsComment
            && (
                first.Type
                    is TokenType.DOT
                        or TokenType.QUESTION_DOT
                        or TokenType.PIPE
                        or TokenType.AND
                        or TokenType.OR
                        or TokenType.QUESTION_QUESTION
                        or TokenType.QUESTION
                || first.Type == TokenType.COLON && IsTernaryColon(index)
            );

        // ---- The pieces ----

        private int LineBreaks(int from, int to)
        {
            int count = 0;
            for (int i = from; i < to; i++)
            {
                if (source[i] == '\n')
                    count++;
            }
            return count;
        }

        private static bool IsOpener(TokenType type) =>
            type is TokenType.LEFT_PAREN or TokenType.LEFT_SQUARE or TokenType.LEFT_BRACE;

        private static bool IsCloser(TokenType type) =>
            type is TokenType.RIGHT_PAREN or TokenType.RIGHT_SQUARE or TokenType.RIGHT_BRACE;

        private static List<Piece> Pieces(
            string source,
            IReadOnlyList<Token> tokens,
            IReadOnlyList<Comment> comments
        )
        {
            List<int> lineStarts = [0];
            for (int i = 0; i < source.Length; i++)
            {
                if (source[i] == '\n')
                    lineStarts.Add(i + 1);
            }

            int Offset(int line, int column) => lineStarts[line - 1] + column - 1;

            List<Piece> pieces = [];
            for (int i = 0; i < tokens.Count && tokens[i].Type != TokenType.EOF; i++)
            {
                Token token = tokens[i];
                int start = Offset(token.Line, token.Column);

                if (token.Type == TokenType.INTERPOLATION)
                {
                    // A string with interpolations runs to the piece that closes it, strings
                    // inside its ${...} included: copy all of it as written.
                    int depth = 0;
                    int j = i;
                    for (; j < tokens.Count; j++)
                    {
                        Token t = tokens[j];
                        if (t.Type == TokenType.INTERPOLATION && t.Lexeme.StartsWith('"'))
                            depth++;
                        else if (t.Type == TokenType.STRING && t.Lexeme.StartsWith('}'))
                            depth--;
                        if (depth == 0)
                            break;
                    }

                    Token last = tokens[Math.Min(j, tokens.Count - 1)];
                    pieces.Add(
                        new Piece(
                            TokenType.STRING,
                            start,
                            Offset(last.Line, last.Column) + last.Lexeme.Length
                        )
                        {
                            Token = token,
                        }
                    );
                    i = j;
                    continue;
                }

                pieces.Add(
                    new Piece(token.Type, start, start + token.Lexeme.Length) { Token = token }
                );
            }

            foreach (Comment comment in comments)
            {
                int start = Offset(comment.Line, comment.Column);
                string text = comment.Text.TrimEnd('\r');
                pieces.Add(new Piece(TokenType.EOF, start, start + text.Length, IsComment: true));
            }

            pieces.Sort((x, y) => x.Start.CompareTo(y.Start));
            return pieces;
        }
    }
}
