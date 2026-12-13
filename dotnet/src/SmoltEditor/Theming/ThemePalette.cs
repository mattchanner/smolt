using Avalonia.Media;

namespace SmoltEditor.Theming;

/// <summary>
/// Every colour the editor draws with, worked out from a <see cref="ColorTheme"/>. A theme
/// made for VS Code or TextMate sets only some of the keys this reads, so each colour falls
/// back to related keys and then to a mix of the theme's background and text.
/// </summary>
public sealed class ThemePalette
{
    public ThemePalette(ColorTheme theme)
    {
        Theme = theme;
        bool dark = theme.IsDark;

        Ground = Pick("editor.background") ?? (dark ? Rgb(0x1E1E1E) : Rgb(0xFFFFFF));
        EditorText = Pick("editor.foreground")
            ?? theme.Style("source").Foreground
            ?? Pick("foreground")
            ?? (dark ? Rgb(0xD4D4D4) : Rgb(0x000000));
        Text = Opaque(Pick("foreground") ?? EditorText, Ground);
        Chrome = Opaque(
            Pick("sideBar.background", "panel.background", "editorGroupHeader.tabsBackground")
                ?? Mix(Ground, Text, 0.04),
            Ground
        );
        Raised = Opaque(
            Pick("list.hoverBackground", "input.background", "dropdown.background")
                ?? Mix(Chrome, Text, 0.08),
            Chrome
        );
        if (Close(Raised, Chrome))
            Raised = Mix(Chrome, Text, 0.08);
        Line = Opaque(
            Pick("panel.border", "sideBar.border", "editorGroup.border", "contrastBorder")
                ?? Mix(Chrome, Text, 0.14),
            Chrome
        );
        Muted = Opaque(Pick("descriptionForeground") ?? Mix(Text, Chrome, 0.3), Chrome);
        Faint = Opaque(Pick("editorLineNumber.foreground") ?? Mix(Text, Ground, 0.55), Ground);

        Accent = Opaque(
            Pick("textLink.foreground", "focusBorder", "button.background")
                ?? (dark ? Rgb(0x6FD3C1) : Rgb(0x12877A)),
            Chrome
        );
        RunBackground = Opaque(Pick("button.background") ?? Accent, Chrome);
        RunForeground = Opaque(Pick("button.foreground") ?? Contrast(RunBackground), RunBackground);
        RunHover = Opaque(Pick("button.hoverBackground") ?? Mix(RunBackground, Text, 0.15), Chrome);
        RunPressed = Mix(RunBackground, Ground, 0.2);

        Error = Opaque(
            Pick("editorError.foreground", "errorForeground")
                ?? (dark ? Rgb(0xF0716A) : Rgb(0xE51400)),
            Ground
        );
        ErrorBorder = Mix(Error, Chrome, 0.5);
        ErrorWash = WithAlpha(Error, 0x33);
        // VS Code's own warning colours when the theme sets none.
        Warning = Opaque(
            Pick("editorWarning.foreground", "list.warningForeground")
                ?? (dark ? Rgb(0xCCA700) : Rgb(0xBF8803)),
            Ground
        );

        Running = Opaque(
            Pick("statusBar.debuggingBackground") ?? Mix(Accent, Ground, 0.55),
            Chrome
        );
        RunningText = Opaque(Pick("statusBar.debuggingForeground") ?? Contrast(Running), Running);
        RunningLine = Mix(Running, RunningText, 0.3);
        // A selected row in a list or tree: the theme's own, else a quiet tint of the accent,
        // faded towards the panel while its text needs more contrast, and given black or white
        // text if fading half way is not enough.
        ListSelectionText = Opaque(Pick("list.activeSelectionForeground") ?? Text, Chrome);
        ListSelection = Readable(
            Opaque(
                Pick("list.activeSelectionBackground", "list.inactiveSelectionBackground")
                    ?? Mix(Chrome, Accent, dark ? 0.24 : 0.18),
                Chrome
            ),
            ListSelectionText,
            Chrome
        );
        if (ContrastRatio(ListSelectionText, ListSelection) < MinimumContrast)
            ListSelectionText = Contrast(ListSelection);
        ListSelectionDetail = Mix(ListSelectionText, ListSelection, 0.3);
        ListSelectionHover = Mix(ListSelection, ListSelectionText, 0.08);
        if (ContrastRatio(ListSelectionText, ListSelectionHover) < MinimumContrast)
            ListSelectionHover = ListSelection;
        PopupBorder = Opaque(
            Pick("editorWidget.border", "editorSuggestWidget.border") ?? Mix(Line, Text, 0.12),
            Raised
        );

        CurrentLine = Pick("editor.lineHighlightBackground", "editor.lineHighlightBorder")
            ?? Mix(Ground, Text, 0.04);
        Selection = Pick("editor.selectionBackground") ?? (dark ? Rgb(0x264F78) : Rgb(0xADD6FF));
        FindMatch = Pick("editor.findMatchHighlightBackground") ?? WithAlpha(Accent, 0x40);
        BracketFill = Pick("editorBracketMatch.background") ?? WithAlpha(Accent, 0x2A);
        BracketBorder = Pick("editorBracketMatch.border") ?? WithAlpha(Accent, 0x80);
        Caret = Pick("editorCursor.foreground") ?? EditorText;
        Breakpoint = Pick("debugIcon.breakpointForeground") ?? Rgb(0xE5534B);
        PausedArrow = Pick("debugIcon.breakpointCurrentStackframeForeground") ?? Rgb(0xE8C35A);
        PausedLine = Pick("editor.stackFrameHighlightBackground") ?? WithAlpha(PausedArrow, 0x33);

        Keyword = Token("keyword.control.smolt") ?? Accent;
        Declaration = Token("storage.type.smolt") ?? Keyword;
        StringColor = Token("string.quoted.double.smolt") ?? EditorText;
        Function = Token("entity.name.function.smolt") ?? EditorText;
        Builtin = Token("support.function.smolt") ?? Function;
        Parameter = Token("variable.parameter.smolt") ?? EditorText;

        ClassSymbol = Opaque(
            Pick("symbolIcon.classForeground")
                ?? Token("entity.name.type.class.smolt")
                ?? Declaration,
            Raised
        );
        FunctionSymbol = Opaque(Pick("symbolIcon.functionForeground") ?? Function, Raised);
        MethodSymbol = Opaque(Pick("symbolIcon.methodForeground") ?? Function, Raised);
        VariableSymbol = Opaque(Pick("symbolIcon.variableForeground") ?? StringColor, Raised);
        KeywordSymbol = Opaque(Pick("symbolIcon.keywordForeground") ?? Keyword, Raised);
        ConstantSymbol = Opaque(Pick("symbolIcon.constantForeground") ?? Builtin, Raised);
    }

    public ColorTheme Theme { get; }
    public bool IsDark => Theme.IsDark;

    // Window
    public Color Ground { get; }
    public Color Chrome { get; }
    public Color Raised { get; }
    public Color Line { get; }
    public Color Text { get; }
    public Color Muted { get; }
    public Color Faint { get; }
    public Color Accent { get; }
    public Color RunBackground { get; }
    public Color RunForeground { get; }
    public Color RunHover { get; }
    public Color RunPressed { get; }
    public Color Error { get; }
    public Color ErrorBorder { get; }
    public Color ErrorWash { get; }
    public Color Warning { get; }
    public Color Running { get; }
    public Color RunningText { get; }
    public Color RunningLine { get; }
    public Color PopupBorder { get; }
    public Color ListSelection { get; }
    public Color ListSelectionHover { get; }
    public Color ListSelectionText { get; }
    public Color ListSelectionDetail { get; }

    // Editor
    public Color EditorText { get; }
    public Color CurrentLine { get; }
    public Color Selection { get; }
    public Color FindMatch { get; }
    public Color BracketFill { get; }
    public Color BracketBorder { get; }
    public Color Caret { get; }
    public Color Breakpoint { get; }
    public Color PausedArrow { get; }
    public Color PausedLine { get; }

    // Code
    public Color Keyword { get; }
    public Color Declaration { get; }
    public Color StringColor { get; }
    public Color Function { get; }
    public Color Builtin { get; }
    public Color Parameter { get; }

    // Symbols in the Modules panel and the completion list
    public Color ClassSymbol { get; }
    public Color FunctionSymbol { get; }
    public Color MethodSymbol { get; }
    public Color VariableSymbol { get; }
    public Color KeywordSymbol { get; }
    public Color ConstantSymbol { get; }

    /// <summary>The style of a token with this scope, with the editor's text colour when the theme gives none.</summary>
    public TokenStyle Style(string scope)
    {
        TokenStyle style = Theme.Style(scope);
        return style with { Foreground = style.Foreground ?? EditorText };
    }

    private Color? Pick(params string[] keys) =>
        keys.Select(Theme.Color).FirstOrDefault(c => c != null);

    private Color? Token(string scope) => Theme.Style(scope).Foreground;

    private static Color Rgb(uint rgb) =>
        Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    /// <summary>A between b and a: 0 gives a, 1 gives b. Alpha is mixed too.</summary>
    public static Color Mix(Color a, Color b, double amount) =>
        Color.FromArgb(
            (byte)Math.Round(a.A + (b.A - a.A) * amount),
            (byte)Math.Round(a.R + (b.R - a.R) * amount),
            (byte)Math.Round(a.G + (b.G - a.G) * amount),
            (byte)Math.Round(a.B + (b.B - a.B) * amount)
        );

    /// <summary>A see-through colour as it looks over a background, so it can be used where alpha would show what is behind.</summary>
    public static Color Opaque(Color color, Color over)
    {
        if (color.A == 255)
            return color;

        double alpha = color.A / 255.0;
        return Color.FromRgb(
            (byte)Math.Round(over.R + (color.R - over.R) * alpha),
            (byte)Math.Round(over.G + (color.G - over.G) * alpha),
            (byte)Math.Round(over.B + (color.B - over.B) * alpha)
        );
    }

    private static Color WithAlpha(Color color, byte alpha) =>
        Color.FromArgb(alpha, color.R, color.G, color.B);

    private static Color Contrast(Color background) =>
        ThemeReader.Luminance(background) > 0.55 ? Rgb(0x111111) : Rgb(0xFFFFFF);

    /// <summary>The contrast WCAG asks of normal text: 4.5 to 1.</summary>
    public const double MinimumContrast = 4.5;

    /// <summary>The WCAG contrast ratio of two opaque colours, from 1 (the same) to 21 (black on white).</summary>
    public static double ContrastRatio(Color a, Color b)
    {
        double first = RelativeLuminance(a),
            second = RelativeLuminance(b);
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    private static double RelativeLuminance(Color color)
    {
        static double Channel(byte value)
        {
            double c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    /// <summary>
    /// A background moved step by step towards the panel's own colour until the text on it
    /// reaches <see cref="MinimumContrast"/>, but no more than half way, so it still stands out.
    /// </summary>
    private static Color Readable(Color background, Color text, Color panel)
    {
        Color result = background;
        for (int step = 1; step <= 5 && ContrastRatio(text, result) < MinimumContrast; step++)
            result = Mix(background, panel, step / 10.0);
        return result;
    }

    private static bool Close(Color a, Color b) =>
        Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 6;
}
