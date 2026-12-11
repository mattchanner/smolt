using System.Text;

namespace Smolt.DebugAdapter;

/// <summary>Collects what a script writes and hands it on a line at a time, and whatever is left on a flush.</summary>
internal sealed class OutputEventWriter : TextWriter
{
    private readonly Action<string> emit;
    private readonly StringBuilder pending = new();
    private readonly object gate = new();

    // Lines end in \n on every platform, as a terminal shows them.
    public OutputEventWriter(Action<string> emit)
    {
        this.emit = emit;
        NewLine = "\n";
    }

    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        string? line = null;
        lock (gate)
        {
            pending.Append(value);
            if (value == '\n')
                line = Take();
        }

        if (line != null)
            emit(line);
    }

    public override void Write(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return;

        string? lines = null;
        lock (gate)
        {
            pending.Append(value);
            int end = LastIndexOf(pending, '\n');
            if (end >= 0)
            {
                lines = pending.ToString(0, end + 1);
                pending.Remove(0, end + 1);
            }
        }

        if (lines != null)
            emit(lines);
    }

    public override void Flush()
    {
        string? rest;
        lock (gate)
            rest = pending.Length > 0 ? Take() : null;

        if (rest != null)
            emit(rest);
    }

    private string Take()
    {
        string text = pending.ToString();
        pending.Clear();
        return text;
    }

    private static int LastIndexOf(StringBuilder text, char value)
    {
        for (int i = text.Length - 1; i >= 0; i--)
        {
            if (text[i] == value)
                return i;
        }

        return -1;
    }
}
