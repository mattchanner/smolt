using AvaloniaEdit.Document;
using AvaloniaEdit.Indentation;

namespace SmoltEditor.Editor;

/// <summary>Offsets of a bracket and its match.</summary>
public readonly record struct BracketPair(int Open, int Close);

/// <summary>
/// The text logic behind editing conveniences: comment toggling, bracket matching and
/// auto-closing. Kept free of UI so it can be tested on plain text.
/// </summary>
public static class EditorCommands
{
    private const string Openers = "([{";
    private const string Closers = ")]}";

    // ---- Comments ----

    /// <summary>
    /// Comments out the lines with '// ' at their shallowest indentation, or, if every
    /// non-blank line is already a comment, removes one '//' (and a following space) from each.
    /// One undo step.
    /// </summary>
    public static void ToggleComment(TextDocument document, int firstLine, int lastLine)
    {
        List<DocumentLine> lines = Enumerable
            .Range(firstLine, lastLine - firstLine + 1)
            .Select(document.GetLineByNumber)
            .Where(l => document.GetText(l).Trim().Length > 0)
            .ToList();
        if (lines.Count == 0)
            return;

        bool uncomment = lines.All(l =>
            document.GetText(l).TrimStart().StartsWith("//", StringComparison.Ordinal)
        );
        int indent = lines.Min(l => Indentation(document.GetText(l)).Length);

        document.BeginUpdate();
        try
        {
            foreach (DocumentLine line in Enumerable.Reverse(lines))
            {
                string text = document.GetText(line);
                if (uncomment)
                {
                    int slashes = text.IndexOf("//", StringComparison.Ordinal);
                    int length = slashes + 2 < text.Length && text[slashes + 2] == ' ' ? 3 : 2;
                    document.Remove(line.Offset + slashes, length);
                }
                else
                {
                    document.Insert(line.Offset + indent, "// ");
                }
            }
        }
        finally
        {
            document.EndUpdate();
        }
    }

    public static string Indentation(string line) =>
        line[..(line.Length - line.TrimStart().Length)];

    // ---- Bracket matching ----

    /// <summary>
    /// The bracket just before the caret (or else just after it) and its match, ignoring
    /// brackets in strings and comments. Null when there is no bracket there or no match.
    /// </summary>
    public static BracketPair? FindMatchingBracket(string text, int caret)
    {
        bool[] code = CodeMask(text);

        foreach (int at in new[] { caret - 1, caret })
        {
            if (at < 0 || at >= text.Length || !code[at])
                continue;

            int open = Openers.IndexOf(text[at]),
                close = Closers.IndexOf(text[at]);
            if (open >= 0)
                return Scan(text, code, at, +1) is { } match && text[match] == Closers[open]
                    ? new BracketPair(at, match)
                    : null;
            if (close >= 0)
                return Scan(text, code, at, -1) is { } match && text[match] == Openers[close]
                    ? new BracketPair(match, at)
                    : null;
        }

        return null;
    }

    private static int? Scan(string text, bool[] code, int from, int step)
    {
        int depth = 0;
        for (int i = from; i >= 0 && i < text.Length; i += step)
        {
            if (!code[i])
                continue;

            if (Openers.Contains(text[i]))
                depth += step;
            else if (Closers.Contains(text[i]))
                depth -= step;

            if (depth == 0)
                return i;
        }

        return null;
    }

    /// <summary>For each character, whether it is code rather than part of a string or comment.</summary>
    private static bool[] CodeMask(string text)
    {
        bool[] code = new bool[text.Length];
        bool inString = false,
            inComment = false,
            inBlock = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inComment)
            {
                inComment = c != '\n';
            }
            else if (inBlock)
            {
                if (c == '*' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    inBlock = false;
                    i++;
                }
            }
            else if (inString)
            {
                if (c == '\\' && i + 1 < text.Length)
                    i++;
                else
                    inString = c != '"';
            }
            else if (c == '"')
            {
                inString = true;
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                inComment = true;
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                inBlock = true;
                i++;
            }
            else
            {
                code[i] = true;
            }
        }

        return code;
    }

    // ---- Auto-closing ----

    /// <summary>
    /// The closer to insert after a just-typed '(', '[', '{' or '"' (at caret - 1), or null.
    /// Only closes when the caret is in code and followed by nothing, a space or punctuation,
    /// so typing before a word or finishing a string isn't disrupted.
    /// </summary>
    public static string? AutoCloseFor(char typed, string text, int caret)
    {
        int typedAt = caret - 1;
        if (typedAt < 0)
            return null;

        LineState state = StateBefore(text, typedAt);
        if (state != LineState.Code)
            return null;

        char next = caret < text.Length ? text[caret] : '\0';
        bool roomAfter =
            next == '\0' || char.IsWhiteSpace(next) || Closers.Contains(next) || next is ';' or ',';
        if (!roomAfter)
            return null;

        if (typed == '"')
        {
            char before = typedAt > 0 ? text[typedAt - 1] : '\0';
            return char.IsAsciiLetterOrDigit(before) || before is '_' or '"' ? null : "\"";
        }

        int open = Openers.IndexOf(typed);
        return open < 0 ? null : Closers[open].ToString();
    }

    /// <summary>True when typing a closer should just move past the same closer after the caret.</summary>
    public static bool ShouldStepOver(char typed, string text, int caret)
    {
        if (caret >= text.Length || text[caret] != typed)
            return false;

        LineState state = StateBefore(text, caret);
        return typed == '"'
            ? state == LineState.String
            : Closers.Contains(typed) && state == LineState.Code;
    }

    /// <summary>True when the caret sits between a bracket or quote pair with nothing inside, like "(|)".</summary>
    public static bool IsInsideEmptyPair(string text, int caret)
    {
        if (caret <= 0 || caret >= text.Length)
            return false;

        char before = text[caret - 1],
            after = text[caret];
        int open = Openers.IndexOf(before);
        return open >= 0 ? Closers[open] == after : before == '"' && after == '"';
    }

    private enum LineState
    {
        Code,
        String,

        /// <summary>In a string, straight after a '\\', so the next character is escaped.</summary>
        Escape,
        Comment,
    }

    /// <summary>Whether a position is in code, a string or a comment, judging from its line.</summary>
    private static LineState StateBefore(string text, int position)
    {
        int start = position == 0 ? 0 : text.LastIndexOf('\n', position - 1) + 1;
        bool inString = false;
        for (int i = start; i < position; i++)
        {
            if (inString && text[i] == '\\')
            {
                if (++i >= position)
                    return LineState.Escape;
            }
            else if (text[i] == '"')
                inString = !inString;
            else if (!inString && text[i] == '/' && i + 1 < position && text[i + 1] == '/')
                return LineState.Comment;
            else if (!inString && text[i] == '/' && i + 1 < position && text[i + 1] == '*')
            {
                int end = text.IndexOf("*/", i + 2, position - i - 2, StringComparison.Ordinal);
                if (end < 0)
                    return LineState.Comment;
                i = end + 1;
            }
        }

        return inString ? LineState.String : LineState.Code;
    }
}

/// <summary>
/// Indents a line like the one above it, one level deeper after a '{', and one level
/// shallower when the line starts with '}'.
/// </summary>
public sealed class SmoltIndentationStrategy(int indentationSize) : IIndentationStrategy
{
    public void IndentLine(TextDocument document, DocumentLine line)
    {
        DocumentLine? previous = line.PreviousLine;
        while (previous != null && document.GetText(previous).Trim().Length == 0)
            previous = previous.PreviousLine;
        if (previous == null)
            return;

        string above = document.GetText(previous);
        int width = EditorCommands.Indentation(above).Length;
        if (above.TrimEnd().EndsWith('{'))
            width += indentationSize;

        string text = document.GetText(line);
        if (text.TrimStart().StartsWith('}'))
            width = Math.Max(0, width - indentationSize);

        int current = EditorCommands.Indentation(text).Length;
        document.Replace(line.Offset, current, new string(' ', width));
    }

    public void IndentLines(TextDocument document, int beginLine, int endLine)
    {
        for (int i = beginLine; i <= endLine; i++)
            IndentLine(document, document.GetLineByNumber(i));
    }
}
