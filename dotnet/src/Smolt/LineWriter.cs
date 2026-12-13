using System.Text;

namespace Smolt;

/// <summary>
/// A <see cref="TextWriter"/> that hands each line written to it to a function, without its line
/// break, so a host can send what a script prints, and its errors, to a logger:
/// <c>new SmoltLang(new LineWriter(line => logger.LogInformation("{Line}", line)), ...)</c>.
/// A line ends at "\n" or "\r\n". Text after the last line break is held until more arrives, or
/// <see cref="Flush"/> or <see cref="TextWriter.Dispose()"/> hands it on as a line of its own.
/// Safe to share between threads; each line goes out whole.
/// </summary>
/// <param name="line">Called once for each complete line, on the thread that wrote its end.</param>
public sealed class LineWriter(Action<string> line) : TextWriter
{
    private readonly Action<string> line = line ?? throw new ArgumentNullException(nameof(line));
    private readonly StringBuilder pending = new();
    private readonly Lock gate = new();

    public override Encoding Encoding => Encoding.Unicode;

    public override void Write(char value) => Write([value]);

    public override void Write(string? value) => Write(value.AsSpan());

    public override void Write(char[] buffer, int index, int count) =>
        Write(buffer.AsSpan(index, count));

    public override void Write(ReadOnlySpan<char> buffer) => Append(buffer, endsLine: false);

    // A line and its break are taken in one go, so another thread's text can't come between them.
    public override void WriteLine() => Append([], endsLine: true);

    public override void WriteLine(string? value) => Append(value.AsSpan(), endsLine: true);

    public override void WriteLine(ReadOnlySpan<char> buffer) => Append(buffer, endsLine: true);

    private void Append(ReadOnlySpan<char> buffer, bool endsLine)
    {
        List<string>? lines = null;
        lock (gate)
        {
            while (true)
            {
                int end = buffer.IndexOf('\n');
                if (end < 0)
                {
                    pending.Append(buffer);
                    if (endsLine)
                        Take(ref lines);
                    break;
                }

                pending.Append(buffer[..end]);
                buffer = buffer[(end + 1)..];
                Take(ref lines);
            }
        }

        // Outside the lock, so a slow sink doesn't hold up other writers' text.
        if (lines != null)
        {
            foreach (string text in lines)
                line(text);
        }
    }

    /// <summary>Ends the pending line, without a "\r" before its "\n".</summary>
    private void Take(ref List<string>? lines)
    {
        if (pending.Length > 0 && pending[^1] == '\r')
            pending.Length--;

        (lines ??= []).Add(pending.ToString());
        pending.Clear();
    }

    /// <summary>Hands on the text after the last line break, if there is any, as a line.</summary>
    public override void Flush()
    {
        string text;
        lock (gate)
        {
            if (pending.Length == 0)
                return;

            text = pending.ToString();
            pending.Clear();
        }

        line(text);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            Flush();
        base.Dispose(disposing);
    }
}
