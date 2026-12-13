using System.Text;

namespace ShopRules.Scripting;

/// <summary>
/// Sends what a script prints to an ILogger, a line at a time. SmoltLang writes to a TextWriter,
/// so a host that logs needs this adapter (one of the findings in docs/plans/host-showcase.md).
/// A SmoltLang writes from one thread at a time, so this needs no lock.
/// </summary>
public sealed class LogWriter(ILogger logger, LogLevel level, string shop, string file) : TextWriter
{
    private readonly StringBuilder line = new();

    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        if (value == '\n')
            Flush();
        else if (value != '\r')
            line.Append(value);
    }

    public override void Write(string? value)
    {
        foreach (char c in value ?? "")
            Write(c);
    }

    public override void Flush()
    {
        if (line.Length == 0)
            return;

        logger.Log(level, "{Shop}/{File}: {Text}", shop, file, line.ToString());
        line.Clear();
    }
}
