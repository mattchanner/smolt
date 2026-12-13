using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace SmoltEditor.Theming;

/// <summary>
/// Puts a theme's colours and the code font into the application's resources, which the
/// window's styles use through DynamicResource, and sets Fluent's light or dark controls to match.
/// </summary>
public static class ThemeApplier
{
    /// <summary>The fonts tried after the chosen one, for characters it doesn't have or when it isn't installed.</summary>
    public const string FallbackFonts = "Cascadia Code, JetBrains Mono, Consolas, Menlo, monospace";

    public static void Apply(Application app, ThemePalette palette)
    {
        Set(app, "GroundBrush", palette.Ground);
        Set(app, "ChromeBrush", palette.Chrome);
        Set(app, "RaisedBrush", palette.Raised);
        Set(app, "LineBrush", palette.Line);
        Set(app, "TextBrush", palette.Text);
        Set(app, "EditorTextBrush", palette.EditorText);
        Set(app, "MutedBrush", palette.Muted);
        Set(app, "FaintBrush", palette.Faint);
        Set(app, "AccentBrush", palette.Accent);
        Set(app, "ErrorBrush", palette.Error);
        Set(app, "ErrorBorderBrush", palette.ErrorBorder);
        Set(app, "ErrorWashBrush", palette.ErrorWash);
        Set(app, "WarningBrush", palette.Warning);
        Set(app, "RunBrush", palette.RunBackground);
        Set(app, "RunTextBrush", palette.RunForeground);
        Set(app, "RunHoverBrush", palette.RunHover);
        Set(app, "RunPressedBrush", palette.RunPressed);
        Set(app, "RunningBrush", palette.Running);
        Set(app, "RunningTextBrush", palette.RunningText);
        Set(app, "RunningLineBrush", palette.RunningLine);
        Set(app, "PopupBorderBrush", palette.PopupBorder);
        SetListSelection(app, palette);
        SetSymbol(app, "ClassSymbol", palette.ClassSymbol, palette);
        SetSymbol(app, "FunctionSymbol", palette.FunctionSymbol, palette);
        SetSymbol(app, "VariableSymbol", palette.VariableSymbol, palette);
        SetSymbol(app, "ModuleSymbol", palette.KeywordSymbol, palette);

        ThemeVariant variant = palette.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        if (
            app.Styles.OfType<FluentTheme>().FirstOrDefault() is { } fluent
            && fluent.Palettes.TryGetValue(variant, out ColorPaletteResources? controls)
        )
        {
            controls.Accent = palette.Accent;
            controls.AltHigh = palette.Ground;
            controls.RegionColor = palette.Chrome;
            controls.BaseHigh = palette.Text;
            controls.ChromeMediumLow = palette.Chrome;
            controls.ChromeMedium = palette.Raised;
            controls.ChromeHigh = palette.Line;
            controls.ErrorText = palette.Error;
        }

        app.RequestedThemeVariant = variant;
    }

    /// <summary>Uses a font family for code everywhere, with the usual code fonts behind it.</summary>
    public static void ApplyCodeFont(Application app, string? family) =>
        app.Resources["CodeFont"] = CodeFont(family);

    public static FontFamily CodeFont(string? family) =>
        new(string.IsNullOrWhiteSpace(family) ? FallbackFonts : $"{family}, {FallbackFonts}");

    private static void Set(Application app, string key, Color color) =>
        app.Resources[key] = new SolidColorBrush(color);

    // Fluent tints a selected row with the accent at full strength, which a light accent such as
    // mint leaves too pale for the text on it. These are the keys its list and tree items read.
    private static void SetListSelection(Application app, ThemePalette palette)
    {
        Set(app, "ListSelectionTextBrush", palette.ListSelectionText);
        Set(app, "ListSelectionDetailBrush", palette.ListSelectionDetail);
        Set(app, "SystemControlHighlightListAccentLowBrush", palette.ListSelection);
        Set(app, "SystemControlHighlightListAccentMediumBrush", palette.ListSelectionHover);
        Set(app, "SystemControlHighlightListAccentHighBrush", palette.ListSelectionHover);
        foreach (string state in new[] { "", "PointerOver", "Pressed" })
        {
            Set(
                app,
                "TreeViewItemBackgroundSelected" + state,
                state == "" ? palette.ListSelection : palette.ListSelectionHover
            );
            Set(app, "TreeViewItemForegroundSelected" + state, palette.ListSelectionText);
        }
    }

    // A symbol badge: its letter in the symbol's colour, with a quieter edge of the same hue.
    private static void SetSymbol(Application app, string name, Color color, ThemePalette palette)
    {
        Set(app, name + "Brush", color);
        Set(app, name + "BorderBrush", ThemePalette.Mix(color, palette.Chrome, 0.5));
    }
}
