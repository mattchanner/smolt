using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SmoltEditor.Theming;

namespace SmoltEditor.ViewModels;

/// <summary>The colour theme and the code font, chosen in Preferences.</summary>
public partial class MainWindowViewModel
{
    /// <summary>The built-in themes and the ones the user has imported.</summary>
    public ThemeCatalog Themes { get; }

    /// <summary>The font families Preferences offers; the installed fixed-width fonts by default.</summary>
    public Func<IReadOnlyList<string>> FontFamilies { get; set; } = CodeFonts.Installed;

    /// <summary>The id of the colour theme (see <see cref="ThemeCatalog"/>).</summary>
    [ObservableProperty]
    private string themeId;

    /// <summary>Every colour the window and the script are drawn with, from the theme.</summary>
    [ObservableProperty]
    private ThemePalette palette;

    /// <summary>The font family for code; null for the default code fonts.</summary>
    [ObservableProperty]
    private string? codeFontFamily;

    /// <summary>The script's font size from Preferences; zooming changes the size from here, and resetting comes back to it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZoomed), nameof(ZoomText))]
    private double baseFontSize;

    partial void OnThemeIdChanged(string value)
    {
        Palette = new ThemePalette(Themes.Load(value));
        SaveSettings();
    }

    partial void OnCodeFontFamilyChanged(string? value) => SaveSettings();

    partial void OnBaseFontSizeChanged(double value)
    {
        EditorFontSize = value;
        SaveSettings();
    }

    [RelayCommand]
    private async Task ShowPreferencesAsync()
    {
        PreferencesViewModel preferences = new(this);
        if (!await dialogs.ShowPreferencesAsync(preferences))
            preferences.Revert();
    }

    /// <summary>Asks for a theme file; used by Preferences.</summary>
    internal Task<string?> PickThemeFileAsync() => dialogs.PickThemeFileAsync();
}
