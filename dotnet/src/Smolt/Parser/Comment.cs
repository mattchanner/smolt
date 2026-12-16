namespace Smolt.Parser;

/// <summary>A '//' comment, or a '/* ... */' one, which may span lines.</summary>
/// <param name="Text">The comment including its leading '//', or its '/*' and '*/'.</param>
/// <param name="OwnLine">True when nothing but whitespace comes before it on its line.</param>
public record Comment(int Line, int Column, string Text, bool OwnLine)
{
    public bool IsBlock => Text.StartsWith("/*", StringComparison.Ordinal);

    /// <summary>The line the comment ends on: its own line unless it is a block comment spanning lines.</summary>
    public int EndLine { get; } = Line + Text.Count(c => c == '\n');

    /// <summary>
    /// The comment's lines as documentation: without the slashes (and one space after them), or
    /// for a block comment without '/*', '*/' and the '*' that starts each line, if any.
    /// </summary>
    public IEnumerable<string> DocLines()
    {
        if (!IsBlock)
        {
            string text = Text[2..];
            yield return (text.StartsWith(' ') ? text[1..] : text).TrimEnd();
            yield break;
        }

        string body = Text[2..^2].TrimStart('*');
        string[] lines = body.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.StartsWith('*'))
                line = line[1..].TrimStart();
            // A first or last line holding nothing but the comment's opening or closing.
            if (line.Length == 0 && (i == 0 || i == lines.Length - 1))
                continue;
            yield return line;
        }
    }

    /// <summary>
    /// The documentation from own-line comments ending directly above a line (no blank line
    /// between), keyed by the line each ends on; null when there are none.
    /// </summary>
    public static string? DocAbove(int line, IReadOnlyDictionary<int, Comment> ownLineByEnd)
    {
        List<string> lines = [];
        for (int above = line - 1; ownLineByEnd.TryGetValue(above, out Comment? comment); )
        {
            lines.InsertRange(0, comment.DocLines());
            above = comment.Line - 1;
        }

        return lines.Count == 0 ? null : string.Join("\n", lines);
    }
}
