using System.Globalization;
using System.Text;
using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt;

/// <summary>
/// How the command line colours what it writes to a terminal, in the colours of the Smolt
/// editor's themes (Smolt Dark, or Smolt Light on a light background): source and values by
/// <see cref="Highlighter"/>, errors and warnings with the line they are on and a mark under
/// the place, help() by what each line is, the stack trace and log levels.
/// </summary>
/// <param name="dark">Whether the terminal's background is dark.</param>
/// <param name="trueColor">Whether it takes 24-bit colour; otherwise the nearest of 256 is used.</param>
public sealed class Styles(bool dark, bool trueColor)
{
    public const string Reset = "\e[0m";
    public const string Bold = "\e[1m";
    public const string Italic = "\e[3m";

    // The token colours of SmoltEditor/Assets/Themes/smolt-dark.json and smolt-light.json
    // (TerminalTests checks they agree), and their error, warning and line-number colours.
    public static readonly IReadOnlyDictionary<string, (string Dark, string Light)> Theme =
        new Dictionary<string, (string Dark, string Light)>()
        {
            ["keyword"] = ("#5FC6B4", "#1B6B62"),
            ["keyword.operator"] = ("#A9CFC7", "#4E6C67"),
            ["string"] = ("#FFA58F", "#B4442B"),
            ["punctuation.section.interpolation"] = ("#5FC6B4", "#1B6B62"),
            ["constant.numeric"] = ("#F6C9A0", "#9A5B12"),
            ["entity.name.function"] = ("#BDEBE2", "#13806F"),
            ["entity.name.type"] = ("#FFFFFF", "#1A2633"),
            ["variable.language"] = ("#F49A84", "#C24E35"),
            ["comment"] = ("#8FA5B8", "#627789"),
            ["editorError.foreground"] = ("#F47A60", "#C2412A"),
            ["editorWarning.foreground"] = ("#F2C46D", "#9A6700"),
            ["editorLineNumber.foreground"] = ("#5E7689", "#8FA5B8"),
        };

    /// <summary>
    /// Styles for this terminal: light when SMOLT_THEME is "light", or COLORFGBG (set by some
    /// terminals) gives a light background; 24-bit on Windows or where COLORTERM says so.
    /// </summary>
    public static Styles ForTerminal()
    {
        string? theme = System.Environment.GetEnvironmentVariable("SMOLT_THEME");
        bool dark = theme switch
        {
            "light" => false,
            "dark" => true,
            _ => !IsLightBackground(System.Environment.GetEnvironmentVariable("COLORFGBG")),
        };
        bool trueColor =
            OperatingSystem.IsWindows()
            || System.Environment.GetEnvironmentVariable("COLORTERM") is "truecolor" or "24bit";
        return new Styles(dark, trueColor);
    }

    /// <summary>Whether COLORFGBG ("15;0": foreground;background) names a light background: 7, or 9 to 15.</summary>
    public static bool IsLightBackground(string? colorFgBg) =>
        colorFgBg?.Split(';')[^1] is { } last
        && int.TryParse(last, CultureInfo.InvariantCulture, out int background)
        && background is 7 or (>= 9 and <= 15);

    private string Color(string key)
    {
        string hex = dark ? Theme[key].Dark : Theme[key].Light;
        byte Part(int at) =>
            byte.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Repl.ColorEscape(Part(1), Part(3), Part(5), trueColor);
    }

    public string Error => Color("editorError.foreground");
    public string Warning => Color("editorWarning.foreground");
    public string Muted => Color("editorLineNumber.foreground");
    public string Accent => Color("keyword");
    public string Prose => Color("comment");

    /// <summary>The escape that starts each kind, or null to leave it in the terminal's own colour.</summary>
    public string? ColorOf(HighlightKind kind) =>
        kind switch
        {
            HighlightKind.Keyword => Color("keyword"),
            HighlightKind.Self => Italic + Color("variable.language"),
            HighlightKind.Constant or HighlightKind.Number => Color("constant.numeric"),
            HighlightKind.String => Color("string"),
            HighlightKind.Interpolation => Color("punctuation.section.interpolation"),
            HighlightKind.Comment => Italic + Color("comment"),
            HighlightKind.Function => Color("entity.name.function"),
            HighlightKind.Type => Bold + Color("entity.name.type"),
            HighlightKind.Operator => Color("keyword.operator"),
            _ => null,
        };

    /// <summary>
    /// <paramref name="source"/> coloured. When it carries on from <paramref name="context"/>
    /// (an entry's earlier lines), it is coloured as part of it, so a line inside a string or
    /// comment left open above is coloured as one; only <paramref name="source"/> is returned.
    /// </summary>
    public string Code(string source, string context = "")
    {
        string whole = context + source;
        StringBuilder text = new();
        int at = context.Length;
        foreach (HighlightSpan span in Highlighter.Highlight(whole))
        {
            int start = Math.Max(span.Start, context.Length),
                end = span.Start + span.Length;
            if (end <= start || ColorOf(span.Kind) is not { } color)
                continue;
            text.Append(whole, at, start - at);
            text.Append(color).Append(whole, start, end - start).Append(Reset);
            at = end;
        }
        return text.Append(whole, at, whole.Length - at).ToString();
    }

    /// <summary>A value the REPL shows: laid out over lines when it is wider than the terminal, and coloured.</summary>
    public string Value(string text, int width) => Code(ValueLayout.Lay(text, width));

    /// <summary>
    /// A line help() prints: headings in the accent, code coloured as code, prose in the
    /// comment colour, wrapped at <paramref name="width"/> under its own indent.
    /// </summary>
    public string Help(HelpLine line, int width = int.MaxValue)
    {
        string text = line.Text.TrimStart(' ');
        string indent = line.Text[..(line.Text.Length - text.Length)];
        return line.Kind switch
        {
            HelpLineKind.Heading => indent + Bold + Accent + text + Reset,
            HelpLineKind.Code => indent + Code(text),
            HelpLineKind.Text => string.Join(
                '\n',
                Wrapped(text, Math.Max(width - indent.Length - 1, 20))
                    .Select(part => indent + Prose + part + Reset)
            ),
            _ => line.Text,
        };
    }

    /// <summary>The text in lines of at most <paramref name="width"/>, broken at spaces; a longer word stands alone.</summary>
    public static IEnumerable<string> Wrapped(string text, int width)
    {
        StringBuilder line = new();
        foreach (string word in text.Split(' '))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > width)
            {
                yield return line.ToString();
                line.Clear();
            }
            if (line.Length > 0)
                line.Append(' ');
            line.Append(word);
        }
        yield return line.ToString();
    }

    /// <summary>
    /// An error or warning as the command line shows it in colour: what <see cref="Diagnostic.ToString"/>
    /// says, then the line of source it is on with a mark under the place, when
    /// <paramref name="sourceOf"/> gives the text of its file (null for the script being run).
    /// </summary>
    public string Diagnostic(Diagnostic diagnostic, Func<string?, string?> sourceOf)
    {
        string where =
            diagnostic.File == null
                ? $"line {diagnostic.Line}"
                : $"{Path.GetFileName(diagnostic.File)} line {diagnostic.Line}";
        string color = diagnostic.IsWarning ? Warning : Error;

        StringBuilder text = new();
        if (diagnostic.Kind == DiagnosticKind.Runtime)
        {
            text.Append(Bold).Append(color).Append(diagnostic.Message).Append(Reset);
            if (diagnostic.Line > 0)
                text.Append('\n').Append(Muted).Append('[').Append(where).Append(']').Append(Reset);
        }
        else
        {
            text.Append(Muted).Append('[').Append(where).Append("] ").Append(Reset);
            text.Append(Bold).Append(color).Append(diagnostic.IsWarning ? "Warning" : "Error");
            text.Append(Reset).Append(diagnostic.Where).Append(": ").Append(diagnostic.Message);
        }

        string? excerpt = Excerpt(diagnostic, sourceOf, color);
        if (excerpt != null)
            text.Append('\n').Append(excerpt);
        return text.ToString();
    }

    /// <summary>
    /// The diagnostic's line, coloured, with its number, and a mark under its place:
    /// <code>
    ///   3 | let total = price * qty
    ///     |                     ^^^
    /// </code>
    /// Null when the place or the text isn't known.
    /// </summary>
    private string? Excerpt(Diagnostic diagnostic, Func<string?, string?> sourceOf, string color)
    {
        if (diagnostic.Line < 1 || sourceOf(diagnostic.File) is not { } source)
            return null;

        string[] lines = source.ReplaceLineEndings("\n").Split('\n');
        if (diagnostic.Line > lines.Length)
            return null;

        string line = lines[diagnostic.Line - 1];
        // Tabs become spaces so the mark lines up under them.
        int column = Math.Clamp(diagnostic.Column - 1, 0, line.Length);
        int shift = line[..column].Count(c => c == '\t') * 3;
        string shown = line.Replace("\t", "    ");
        if (shown.Trim().Length == 0)
            return null;

        string number = diagnostic.Line.ToString(CultureInfo.InvariantCulture);
        string gutter = new(' ', number.Length + 2);
        int length = Math.Clamp(diagnostic.Length, 1, Math.Max(1, shown.Length - column - shift));
        string context = string.Join('\n', lines[..(diagnostic.Line - 1)]);
        if (context.Length > 0)
            context += "\n";

        return $"{Muted} {number} | {Reset}{Code(line, context).Replace("\t", "    ")}\n"
            + $"{Muted}{gutter}| {Reset}{new string(' ', column + shift)}{Bold}{color}{new string('^', length)}{Reset}";
    }

    /// <summary>A line of the stack trace under a runtime error.</summary>
    public string StackLine(string line) => Muted + line + Reset;

    /// <summary>The REPL's prompt.</summary>
    public string Prompt(string prompt) => Muted + prompt + Reset;

    /// <summary>A script's log message, "warn: stock is low sku=A1", with its level coloured.</summary>
    public string LogEntry(ScriptLogEntry entry)
    {
        string text = entry.ToString();
        int colon = text.IndexOf(':', StringComparison.Ordinal);
        string color = entry.Level switch
        {
            ScriptLogLevel.Debug => Muted,
            ScriptLogLevel.Info => Accent,
            ScriptLogLevel.Warning => Warning,
            _ => Error,
        };
        return colon < 0 ? text : color + text[..(colon + 1)] + Reset + text[(colon + 1)..];
    }
}
