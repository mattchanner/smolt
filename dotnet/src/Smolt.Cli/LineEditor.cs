using System.Globalization;
using System.Text;

namespace Smolt;

/// <summary>
/// Reads a line from the keyboard for the REPL, colouring it as it is typed and keeping a
/// history. It redraws the whole line (which may wrap) after each key, from the prompt's row.
/// <list type="bullet">
/// <item>Left, Right, Home, End (Ctrl+A, Ctrl+E), and Ctrl+Left/Right by word, move.</item>
/// <item>Backspace and Delete remove a character; Ctrl+Backspace (Ctrl+W) the word before;
/// Ctrl+U everything before the cursor, Ctrl+K everything after; Escape the whole line.</item>
/// <item>Up and Down step through the history; Tab puts in four spaces; Ctrl+L clears the screen.</item>
/// <item>Ctrl+C drops the entry (<see cref="OperationCanceledException"/>); Ctrl+D on an empty
/// line, or Ctrl+Z on Windows, ends the input (null).</item>
/// </list>
/// </summary>
/// <param name="readKey">Reads the next key without showing it.</param>
/// <param name="keyAvailable">Whether another key is waiting: a paste, which is drawn once it has all arrived.</param>
/// <param name="width">The terminal's width in character cells.</param>
/// <param name="styles">The colours of the prompt and what is typed.</param>
public sealed class LineEditor(
    Func<ConsoleKeyInfo> readKey,
    Func<bool> keyAvailable,
    TextWriter output,
    Func<int> width,
    Styles styles
)
{
    /// <summary>The most lines the history keeps.</summary>
    public const int HistoryLimit = 500;

    private readonly List<string> history = [];

    /// <summary>The lines entered, oldest first, without repeats in a row or blank ones.</summary>
    public IReadOnlyList<string> History => history;

    // The line being edited, the cursor's place in it, and the row the terminal's cursor is on,
    // counted from the prompt's row.
    private readonly StringBuilder line = new();
    private int cursor;
    private int cursorRow;

    /// <summary>An editor on the console.</summary>
    public static LineEditor ForConsole(Styles styles) =>
        new(
            () => Console.ReadKey(intercept: true),
            () => Console.KeyAvailable,
            Console.Out,
            Width,
            styles
        );

    /// <summary>The console's width, or 80 when it has none.</summary>
    public static int Width() => Console.WindowWidth > 0 ? Console.WindowWidth : 80;

    /// <summary>Adds lines to the history, as from an earlier session.</summary>
    public void Remember(IEnumerable<string> lines)
    {
        foreach (string text in lines)
            Add(text);
    }

    /// <summary>
    /// Shows <paramref name="prompt"/> and reads a line, coloured as part of
    /// <paramref name="context"/> (the entry's earlier lines).
    /// </summary>
    public string? ReadLine(string prompt, string context = "")
    {
        line.Clear();
        cursor = 0;
        cursorRow = 0;
        int browsing = history.Count;
        string draft = "";
        Render(prompt, context);

        while (true)
        {
            ConsoleKeyInfo key = readKey();
            // AltGr comes as Ctrl+Alt (AltGr+E is € on a German keyboard): that is a character, not a shortcut.
            bool control =
                (key.Modifiers & ConsoleModifiers.Control) != 0
                && (key.Modifiers & ConsoleModifiers.Alt) == 0;
            switch (key.Key)
            {
                case ConsoleKey.Enter:
                    cursor = line.Length;
                    Render(prompt, context);
                    output.Write("\r\n");
                    output.Flush();
                    string entered = line.ToString();
                    Add(entered);
                    return entered;
                case ConsoleKey.Backspace when control:
                    Remove(WordStart(), cursor);
                    break;
                case ConsoleKey.Backspace:
                    if (cursor > 0)
                        Remove(cursor - Step(cursor, -1), cursor);
                    break;
                case ConsoleKey.Delete:
                    if (cursor < line.Length)
                        Remove(cursor, cursor + Step(cursor, 1));
                    break;
                case ConsoleKey.LeftArrow when control:
                    cursor = WordStart();
                    break;
                case ConsoleKey.RightArrow when control:
                    cursor = WordEnd();
                    break;
                case ConsoleKey.LeftArrow:
                    cursor -= cursor > 0 ? Step(cursor, -1) : 0;
                    break;
                case ConsoleKey.RightArrow:
                    cursor += cursor < line.Length ? Step(cursor, 1) : 0;
                    break;
                case ConsoleKey.Home:
                case ConsoleKey.A when control:
                    cursor = 0;
                    break;
                case ConsoleKey.End:
                case ConsoleKey.E when control:
                    cursor = line.Length;
                    break;
                case ConsoleKey.UpArrow:
                case ConsoleKey.DownArrow:
                    int to = browsing + (key.Key == ConsoleKey.UpArrow ? -1 : 1);
                    if (to < 0 || to > history.Count)
                        break;
                    if (browsing == history.Count)
                        draft = line.ToString();
                    browsing = to;
                    Replace(browsing == history.Count ? draft : history[browsing]);
                    break;
                case ConsoleKey.Escape:
                    Replace("");
                    break;
                case ConsoleKey.Tab:
                    Insert("    ");
                    break;
                case ConsoleKey.C when control:
                    cursor = line.Length;
                    Render(prompt, context);
                    output.Write("^C\r\n");
                    output.Flush();
                    throw new OperationCanceledException();
                case ConsoleKey.D when control:
                    if (line.Length == 0)
                    {
                        output.Write("\r\n");
                        output.Flush();
                        return null;
                    }
                    if (cursor < line.Length)
                        Remove(cursor, cursor + Step(cursor, 1));
                    break;
                case ConsoleKey.Z when control && OperatingSystem.IsWindows():
                    if (line.Length == 0)
                    {
                        output.Write("^Z\r\n");
                        output.Flush();
                        return null;
                    }
                    break;
                case ConsoleKey.W when control:
                    Remove(WordStart(), cursor);
                    break;
                case ConsoleKey.U when control:
                    Remove(0, cursor);
                    break;
                case ConsoleKey.K when control:
                    Remove(cursor, line.Length);
                    break;
                case ConsoleKey.L when control:
                    output.Write("\e[2J\e[H");
                    cursorRow = 0;
                    break;
                default:
                    if (key.KeyChar == '\t')
                        Insert("    ");
                    else if (!char.IsControl(key.KeyChar) && key.KeyChar != '\0')
                        Insert(key.KeyChar.ToString());
                    break;
            }

            if (!keyAvailable())
                Render(prompt, context);
        }
    }

    private void Add(string text)
    {
        if (text.Trim().Length == 0 || history.Count > 0 && history[^1] == text)
            return;
        history.Add(text);
        if (history.Count > HistoryLimit)
            history.RemoveAt(0);
    }

    private void Insert(string text)
    {
        line.Insert(cursor, text);
        cursor += text.Length;
    }

    private void Remove(int from, int to)
    {
        line.Remove(from, to - from);
        cursor = from;
    }

    private void Replace(string text)
    {
        line.Clear().Append(text);
        cursor = line.Length;
    }

    /// <summary>How many chars the character before (-1) or after (1) the cursor takes: 2 for a surrogate pair.</summary>
    private int Step(int at, int direction) =>
        direction < 0
            ? at >= 2 && char.IsSurrogatePair(line[at - 2], line[at - 1])
                ? 2
                : 1
            : at + 1 < line.Length && char.IsSurrogatePair(line[at], line[at + 1])
                ? 2
                : 1;

    private int WordStart()
    {
        int at = cursor;
        while (at > 0 && !IsWord(line[at - 1]))
            at--;
        while (at > 0 && IsWord(line[at - 1]))
            at--;
        return at;
    }

    private int WordEnd()
    {
        int at = cursor;
        while (at < line.Length && !IsWord(line[at]))
            at++;
        while (at < line.Length && IsWord(line[at]))
            at++;
        return at;
    }

    private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>
    /// Draws the prompt and line again from the prompt's row, then puts the terminal's cursor
    /// at <see cref="cursor"/>, working out the rows from the width.
    /// </summary>
    private void Render(string prompt, string context)
    {
        int columns = Math.Max(width(), 1);
        string text = line.ToString();
        StringBuilder frame = new();
        if (cursorRow > 0)
            frame.Append(CultureInfo.InvariantCulture, $"\e[{cursorRow}A");
        frame.Append("\r\e[J");
        frame.Append(styles.Prompt(prompt));
        frame.Append(styles.Code(text, context));

        int end = Cells(prompt) + Cells(text);
        // At the last column the terminal waits to wrap until the next character; give it one,
        // so the cursor is surely at the start of the next row.
        if (end > 0 && end % columns == 0)
            frame.Append(" \r");

        int target = Cells(prompt) + Cells(text[..cursor]);
        int up = end / columns - target / columns;
        if (up > 0)
            frame.Append(CultureInfo.InvariantCulture, $"\e[{up}A");
        frame.Append('\r');
        if (target % columns > 0)
            frame.Append(CultureInfo.InvariantCulture, $"\e[{target % columns}C");

        cursorRow = target / columns;
        output.Write(frame.ToString());
        output.Flush();
    }

    /// <summary>
    /// How many character cells text takes: two for wide (East Asian) characters and those
    /// outside the Basic Multilingual Plane (most emoji), none for combining marks.
    /// </summary>
    public static int Cells(string text)
    {
        int cells = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                cells += 2;
                i++;
            }
            else if (
                CharUnicodeInfo.GetUnicodeCategory(c)
                is UnicodeCategory.NonSpacingMark
                    or UnicodeCategory.EnclosingMark
                    or UnicodeCategory.Format
            )
                continue;
            else if (IsWide(c))
                cells += 2;
            else
                cells++;
        }
        return cells;
    }

    private static bool IsWide(char c) =>
        c
            is >= '\u1100'
                and <= '\u115F'
                or >= '\u2E80'
                and <= '\uA4CF'
                or >= '\uAC00'
                and <= '\uD7A3'
                or >= '\uF900'
                and <= '\uFAFF'
                or >= '\uFE30'
                and <= '\uFE4F'
                or >= '\uFF00'
                and <= '\uFF60'
                or >= '\uFFE0'
                and <= '\uFFE6';
}
