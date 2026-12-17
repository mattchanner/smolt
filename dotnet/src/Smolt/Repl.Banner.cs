using System.Globalization;
using System.Text;

namespace Smolt;

public static partial class Repl
{
    /// <summary>
    /// Shown when the REPL starts, as plain text: the mascot, the language's name and version, and how to
    /// leave. <see cref="ColorBanner"/> draws the mascot in colour where the terminal allows.
    /// </summary>
    public static string Banner => $"""

             o            /\
           O          _.-'  '-._
            o       .'          '.     __
                   /   (o)  (o)   \   / /       smolt {SmoltLang.Version}
                  |  .   \__/   .  |-<  |       a small scripting language
                   \              /   \ \
                 _  '._        _.'  _  \_\      {QuitKeys} to quit
                (_'-._ ''----'' _.-'_)

        """;

    // The mascot as pixels, two to a character cell (logo/smolt-mascot.svg, redrawn by hand
    // so the face stays clear): '.' is see-through, the rest are Colors' keys.
    private static readonly string[] Pixels = """
        .................k................
        ................kfk...............
        ...............kfffk..............
        ...............kfffk..............
        ..............kffffk..............
        ............kkkkkkkk..............
        .........kkkkkttkkkkk.............
        ........kkttttttttttkk............
        .......kkttttttttttttkk........kk.
        ......kktpppttttttttttkk......kffk
        .....kktpptttttttttttttkk....kfffk
        .....kttttttttttttttttttkkkkkffffk
        ....kkttttttttttttttttttkkttkfffk.
        ....kttttweettttttweettttktttkffk.
        ....ktttteeetttttteeettttktttkffk.
        ....kmmmmeeemmmmmmeeemmmmkttkfffk.
        ....kmmmmmmmmmmmmmmmmmmmmkkkkffffk
        ....kmmccmmemmmmemmmccmmmk...kfffk
        ....kmmmmmmmeeeemmmmmmmmmk....kffk
        ....kkmmmmmmmmmmmmmmmmmmk......kk.
        ....kkmmmmmmmmmmmmmmmmmmkkk.......
        ..kffkkmmmmmmmmmmmmmmmmkkffk......
        .kffffkkmmmmmmmmmmmmmmkkffffk.....
        kfffffkkkppppppppppppkkkfffffk....
        .kkkkk..kkppppppppppkk..kkkkkk....
        .........kkkkkkkkkkkk.............
        """.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static readonly Dictionary<char, (byte R, byte G, byte B)> Colors = new()
    {
        ['k'] = (0x1B, 0x6B, 0x62), // outline
        ['t'] = (0x5F, 0xC6, 0xB4), // body, top
        ['m'] = (0xBD, 0xEB, 0xE2), // body, lower
        ['p'] = (0xF2, 0xFB, 0xF9), // belly and shine
        ['f'] = (0xF4, 0x7A, 0x60), // fins
        ['c'] = (0xF4, 0x9A, 0x84), // cheeks
        ['e'] = (0x17, 0x38, 0x47), // eyes and smile
        ['w'] = (0xFF, 0xFF, 0xFF), // eye highlights
    };

    /// <summary>
    /// The banner with the mascot drawn in colour from half-block characters (▀ and ▄, so each
    /// character cell is two pixels), using ANSI escapes: 24-bit colour when
    /// <paramref name="trueColor"/>, otherwise the nearest of the 256-colour palette. Only for
    /// a terminal that takes those escapes and can show the two characters.
    /// </summary>
    public static string ColorBanner(bool trueColor)
    {
        const string Reset = "\e[0m";
        (byte, byte, byte) teal = Colors['t'];
        string Fore((byte, byte, byte) c) => "\e[38;" + Code(c, trueColor) + "m";
        string Back((byte, byte, byte) c) => "\e[48;" + Code(c, trueColor) + "m";

        // Text beside the mascot, by row of character cells; the bubbles sit in its empty corner.
        Dictionary<int, string> right = new()
        {
            [5] = "\e[1m" + Fore(teal) + "smolt" + Reset + " \e[2m" + SmoltLang.Version + Reset,
            [6] = "a small scripting language",
            [8] = "\e[2m" + QuitKeys + " to quit" + Reset,
        };
        Dictionary<int, (int Column, char Bubble)> bubbles = new()
        {
            [0] = (7, 'o'),
            [1] = (4, 'O'),
            [2] = (6, 'o'),
        };

        StringBuilder text = new("\n");
        for (int row = 0; row * 2 < Pixels.Length; row++)
        {
            string top = Pixels[row * 2],
                bottom = row * 2 + 1 < Pixels.Length
                    ? Pixels[row * 2 + 1]
                    : new string('.', top.Length);
            StringBuilder line = new("    ");
            for (int x = 0; x < top.Length; x++)
            {
                bool hasTop = Colors.TryGetValue(top[x], out var upper),
                    hasBottom = Colors.TryGetValue(bottom[x], out var lower);
                if (hasTop && hasBottom)
                    line.Append(Fore(upper)).Append(Back(lower)).Append('▀').Append(Reset);
                else if (hasTop)
                    line.Append(Fore(upper)).Append('▀').Append(Reset);
                else if (hasBottom)
                    line.Append(Fore(lower)).Append('▄').Append(Reset);
                else if (bubbles.TryGetValue(row, out var b) && b.Column == x)
                    line.Append(Fore(teal)).Append(b.Bubble).Append(Reset);
                else
                    line.Append(' ');
            }
            if (right.TryGetValue(row, out string? words))
                line.Append("    ").Append(words);
            text.Append(line.ToString().TrimEnd(' ')).Append('\n');
        }
        return text.Append('\n').ToString();
    }

    /// <summary>
    /// The ANSI escape that sets the text colour: 24-bit when <paramref name="trueColor"/>,
    /// otherwise the nearest of the 256-colour palette.
    /// </summary>
    public static string ColorEscape(byte r, byte g, byte b, bool trueColor) =>
        "\e[38;" + Code((r, g, b), trueColor) + "m";

    /// <summary>The colour part of an ANSI colour escape: "2;r;g;b", or "5;n" for the 256-colour palette.</summary>
    private static string Code((byte R, byte G, byte B) c, bool trueColor)
    {
        if (trueColor)
            return string.Create(CultureInfo.InvariantCulture, $"2;{c.R};{c.G};{c.B}");
        // The nearest of the palette's 6x6x6 cube (levels 0, 95, 135, ... 255) and its 24 greys.
        int[] levels = [0, 95, 135, 175, 215, 255];
        static int Nearest(int[] options, int v) =>
            Array.IndexOf(options, options.MinBy(o => Math.Abs(o - v)));
        int r = Nearest(levels, c.R),
            g = Nearest(levels, c.G),
            b = Nearest(levels, c.B);
        int grey = Math.Clamp((c.R + c.G + c.B) / 3 - 8 + 5, 0, 239) / 10,
            greyValue = 8 + 10 * grey;
        static int Distance(int r, int g, int b, (byte R, byte G, byte B) c) =>
            (r - c.R) * (r - c.R) + (g - c.G) * (g - c.G) + (b - c.B) * (b - c.B);
        int code =
            Distance(levels[r], levels[g], levels[b], c)
            <= Distance(greyValue, greyValue, greyValue, c)
                ? 16 + 36 * r + 6 * g + b
                : 232 + grey;
        return string.Create(CultureInfo.InvariantCulture, $"5;{code}");
    }
}
