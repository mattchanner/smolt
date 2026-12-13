using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmoltEditor.Theming;

namespace SmoltEditor.ViewModels;

/// <summary>
/// The Preferences dialog: colour theme, code font and formatting on save. Each change shows in the window at once;
/// <see cref="Revert"/> puts back what was there when the dialog opened.
/// </summary>
public partial class PreferencesViewModel : ObservableObject
{
    private readonly MainWindowViewModel owner;
    private readonly string originalTheme;
    private readonly string? originalFont;
    private readonly double originalSize;
    private readonly bool originalFormatOnSave;

    public PreferencesViewModel(MainWindowViewModel owner)
    {
        this.owner = owner;
        originalTheme = owner.ThemeId;
        originalFont = owner.CodeFontFamily;
        originalSize = owner.BaseFontSize;
        originalFormatOnSave = owner.FormatOnSave;
        formatOnSave = originalFormatOnSave;

        LoadThemes();
        selectedTheme = Themes.FirstOrDefault(t => t.Id == owner.ThemeId)
            ?? Themes.FirstOrDefault();

        List<string> fonts = [DefaultFont, .. owner.FontFamilies()];
        if (originalFont != null && !fonts.Contains(originalFont, StringComparer.OrdinalIgnoreCase))
            fonts.Insert(1, originalFont);
        FontFamilies = fonts;
        fontFamily = originalFont ?? DefaultFont;
        fontSize = originalSize;
    }

    /// <summary>The first entry in the font list: Smolt's usual code fonts (Cascadia Code, then Consolas and others), whichever is installed first.</summary>
    public const string DefaultFont = "Default";

    public ObservableCollection<ThemeEntry> Themes { get; } = [];

    public IReadOnlyList<string> FontFamilies { get; }

    public double MinFontSize => MainWindowViewModel.MinFontSize;

    public double MaxFontSize => MainWindowViewModel.MaxFontSize;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveThemeCommand))]
    private ThemeEntry? selectedTheme;

    [ObservableProperty]
    private string fontFamily;

    [ObservableProperty]
    private double fontSize;

    /// <summary>Whether scripts are formatted each time they are saved.</summary>
    [ObservableProperty]
    private bool formatOnSave;

    partial void OnFormatOnSaveChanged(bool value) => owner.FormatOnSave = value;

    /// <summary>What happened to the last import or removal, shown under the list.</summary>
    [ObservableProperty]
    private string? message;

    /// <summary>Whether themes can be imported: there is a folder to keep them in.</summary>
    public bool CanImport => owner.Themes.UserFolder != null;

    partial void OnSelectedThemeChanged(ThemeEntry? value)
    {
        if (value != null)
            owner.ThemeId = value.Id;
    }

    partial void OnFontFamilyChanged(string value) =>
        owner.CodeFontFamily =
            value == DefaultFont || string.IsNullOrWhiteSpace(value) ? null : value;

    partial void OnFontSizeChanged(double value)
    {
        if (!double.IsNaN(value))
            owner.BaseFontSize = Math.Clamp(Math.Round(value), MinFontSize, MaxFontSize);
    }

    [RelayCommand]
    private async Task ImportThemeAsync()
    {
        if (!CanImport || await owner.PickThemeFileAsync() is not { } path)
            return;

        try
        {
            ThemeEntry imported = owner.Themes.Import(path);
            LoadThemes();
            SelectedTheme = Themes.FirstOrDefault(t => t.Id == imported.Id);
            Message = $"Imported {imported.Name}.";
        }
        catch (ThemeFormatException e)
        {
            Message = e.Message;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = $"The theme couldn't be saved: {e.Message}";
        }
    }

    private bool CanRemoveTheme() => SelectedTheme is { IsBuiltIn: false };

    [RelayCommand(CanExecute = nameof(CanRemoveTheme))]
    private void RemoveTheme()
    {
        if (SelectedTheme is not { IsBuiltIn: false } theme)
            return;

        try
        {
            owner.Themes.Remove(theme);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = $"{theme.Name} couldn't be removed: {e.Message}";
            return;
        }

        LoadThemes();
        SelectedTheme = Themes.FirstOrDefault(t => t.Id == ThemeCatalog.DefaultId);
        Message = $"Removed {theme.Name}.";
    }

    /// <summary>Puts back the theme and font the window had when the dialog opened.</summary>
    public void Revert()
    {
        owner.ThemeId = originalTheme;
        owner.CodeFontFamily = originalFont;
        owner.BaseFontSize = originalSize;
        owner.FormatOnSave = originalFormatOnSave;
    }

    private void LoadThemes()
    {
        Themes.Clear();
        foreach (ThemeEntry entry in owner.Themes.List())
            Themes.Add(entry);
    }
}
