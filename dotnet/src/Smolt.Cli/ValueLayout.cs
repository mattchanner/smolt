using System.Text;

namespace Smolt;

/// <summary>
/// Lays a value's printed form over lines when it is wider than the terminal: a list, set or
/// map opens on its first line, its items fill the lines below, four spaces in, as many to a
/// line as fit, and an item that is itself too wide is laid out the same way on lines of its
/// own. A value that fits, or that isn't a collection, is left as it is.
/// <code>
/// [
///     "at", "chars", "code", "contains", "dedent", "endsWith", "format",
///     "indexOf", "isEmpty"
/// ]
/// </code>
/// </summary>
public static class ValueLayout
{
    private const string Indent = "    ";

    public static string Lay(string text, int width) => Lay(text, "", Math.Max(width, 20));

    private static string Lay(string text, string indent, int width)
    {
        if (indent.Length + text.Length <= width || Opening(text) is not { } open)
            return text;

        List<string> items = Items(text[(open + 1)..^1]);
        if (items.Count == 0)
            return text;

        string inner = indent + Indent;
        StringBuilder laid = new(text[..(open + 1)]);
        StringBuilder line = new();
        foreach (string piece in items)
        {
            string item = Lay(piece, inner, width);
            bool wide = item.Contains('\n');
            if (line.Length > 0 && (wide || inner.Length + line.Length + 2 + item.Length >= width))
            {
                laid.Append('\n').Append(inner).Append(line).Append(',');
                line.Clear();
            }

            if (line.Length > 0)
                line.Append(", ");
            line.Append(item);
            if (wide)
            {
                laid.Append('\n').Append(inner).Append(line).Append(',');
                line.Clear();
            }
        }

        if (line.Length > 0)
            laid.Append('\n').Append(inner).Append(line);
        else
            laid.Length--; // the comma after the last item
        return laid.Append('\n').Append(indent).Append(text[^1]).ToString();
    }

    /// <summary>
    /// Where the bracket opening a collection is ("[1, 2]", "Set {1}", "Map {"a": 1}"), when
    /// that bracket's match ends the text; otherwise null.
    /// </summary>
    private static int? Opening(string text)
    {
        int open = text.IndexOfAny(['[', '{']);
        if (open < 0 || text[open..].Length < 2 || text[^1] != (text[open] == '[' ? ']' : '}'))
            return null;
        if (text[..open].Any(c => c is '"' or '(' or ','))
            return null;
        return Close(text, open) == text.Length - 1 ? open : null;
    }

    /// <summary>The index of the bracket closing the one at <paramref name="open"/>, skipping strings.</summary>
    private static int Close(string text, int open)
    {
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"')
                i = StringEnd(text, i);
            else if (c is '[' or '{' or '(')
                depth++;
            else if (c is ']' or '}' or ')' && --depth == 0)
                return i;
        }
        return -1;
    }

    private static int StringEnd(string text, int quote)
    {
        for (int i = quote + 1; i < text.Length; i++)
        {
            if (text[i] == '\\')
                i++;
            else if (text[i] == '"')
                return i;
        }
        return text.Length - 1;
    }

    /// <summary>The items between a collection's brackets, split at the commas outside strings and brackets.</summary>
    private static List<string> Items(string inside)
    {
        List<string> items = [];
        int depth = 0,
            start = 0;
        for (int i = 0; i < inside.Length; i++)
        {
            char c = inside[i];
            if (c == '"')
                i = StringEnd(inside, i);
            else if (c is '[' or '{' or '(')
                depth++;
            else if (c is ']' or '}' or ')')
                depth--;
            else if (c == ',' && depth == 0)
            {
                items.Add(inside[start..i].Trim());
                start = i + 1;
            }
        }

        if (inside[start..].Trim() is { Length: > 0 } last)
            items.Add(last);
        return items;
    }
}
