using System.Text;

namespace SmoltEditor.Services;

/// <summary>
/// A thread-safe writer that collects text written by a running script; the UI
/// drains it on a timer so heavy output doesn't flood the dispatcher.
/// </summary>
public sealed class BufferedTextWriter : TextWriter
{
    private readonly object gate = new();
    private StringBuilder buffer = new();

    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        lock (gate)
            buffer.Append(value);
    }

    public override void Write(string? value)
    {
        lock (gate)
            buffer.Append(value);
    }

    public override void WriteLine(string? value)
    {
        lock (gate)
            buffer.Append(value).Append('\n');
    }

    /// <summary>Returns complete lines written so far and keeps any partial line.</summary>
    public List<string> DrainLines(bool includePartial = false)
    {
        string text;
        lock (gate)
        {
            text = buffer.ToString();
            int end = includePartial ? text.Length : text.LastIndexOf('\n') + 1;
            buffer = new StringBuilder(text[end..]);
            text = text[..end];
        }

        List<string> lines = [.. text.Split('\n')];
        if (lines.Count > 0 && lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);

        return lines.Select(l => l.TrimEnd('\r')).ToList();
    }
}
