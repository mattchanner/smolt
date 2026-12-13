using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using AvaloniaEdit;
using SmoltEditor.Services;
using SmoltEditor.Theming;
using SmoltEditor.ViewModels;
using SmoltEditor.Views;

namespace SmoltEditor.Tests;

/// <summary>Preferences: the colour theme and the code font, chosen live and kept between sessions.</summary>
public sealed class PreferencesTests : IDisposable
{
    private readonly string folder = Path.Combine(
        Path.GetTempPath(),
        "smolt-prefs-" + Guid.NewGuid().ToString("N")
    );

    public PreferencesTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static MainWindowViewModel Create(
        FakeDialogs dialogs,
        ISettingsStore? settings = null,
        ThemeCatalog? themes = null
    )
    {
        MainWindowViewModel vm = new(
            dialogs,
            openWelcome: false,
            settings: settings,
            themes: themes
        )
        {
            FontFamilies = () => ["Cascadia Mono", "Consolas"],
        };
        return vm;
    }

    [AvaloniaFact]
    public async Task Choosing_a_theme_and_font_applies_at_once_and_is_remembered()
    {
        MemorySettingsStore settings = new();
        FakeDialogs dialogs = new();
        MainWindowViewModel vm = Create(dialogs, settings);
        dialogs.Preferences = p =>
        {
            Assert.Equal("Smolt Dark", p.SelectedTheme!.Name);
            Assert.Equal(PreferencesViewModel.DefaultFont, p.FontFamily);

            p.SelectedTheme = p.Themes.Single(t => t.Name == "Monokai");
            p.FontFamily = "Consolas";
            p.FontSize = 16;

            // Live: the window changes while the dialog is still open.
            Assert.Equal("Monokai", vm.Palette.Theme.Name);
            Assert.Equal("Consolas", vm.CodeFontFamily);
            Assert.Equal(16, vm.EditorFontSize);
            return Task.FromResult(true);
        };

        await vm.ShowPreferencesCommand.ExecuteAsync(null);

        Assert.Equal("monokai", settings.Current.Theme);
        Assert.Equal("Consolas", settings.Current.FontFamily);
        Assert.Equal(16, settings.Current.FontSize);

        MainWindowViewModel next = Create(new FakeDialogs(), settings);
        Assert.Equal("Monokai", next.Palette.Theme.Name);
        Assert.Equal("Consolas", next.CodeFontFamily);
        Assert.Equal(16, next.BaseFontSize);
    }

    [AvaloniaFact]
    public async Task Cancel_puts_back_what_was_there()
    {
        FakeDialogs dialogs = new();
        MainWindowViewModel vm = Create(dialogs);
        dialogs.Preferences = p =>
        {
            p.SelectedTheme = p.Themes.Single(t => t.Name == "Solarized Light");
            p.FontFamily = "Consolas";
            p.FontSize = 20;
            return Task.FromResult(false);
        };

        await vm.ShowPreferencesCommand.ExecuteAsync(null);

        Assert.Equal("Smolt Dark", vm.Palette.Theme.Name);
        Assert.Null(vm.CodeFontFamily);
        Assert.Equal(EditorSettings.DefaultFontSize, vm.BaseFontSize);
    }

    [AvaloniaFact]
    public void Zoom_starts_from_the_chosen_size_and_resetting_comes_back_to_it()
    {
        MainWindowViewModel vm = Create(new FakeDialogs());
        vm.BaseFontSize = 10;

        vm.ZoomInCommand.Execute(null);
        vm.ZoomInCommand.Execute(null);
        Assert.Equal(12, vm.EditorFontSize);
        Assert.True(vm.IsZoomed);
        Assert.Equal("120%", vm.ZoomText);

        vm.ResetZoomCommand.Execute(null);
        Assert.Equal(10, vm.EditorFontSize);
        Assert.False(vm.IsZoomed);
    }

    [AvaloniaFact]
    public async Task A_theme_file_can_be_imported_chosen_and_removed()
    {
        string theme = Path.Combine(folder, "night.json");
        File.WriteAllText(
            theme,
            """
            { "name": "Night Owlet", "type": "dark",
              "colors": { "editor.background": "#011627" },
              "tokenColors": [ { "scope": "keyword", "settings": { "foreground": "#C792EA" } } ] }
            """
        );
        FakeDialogs dialogs = new() { ThemePath = theme };
        MainWindowViewModel vm = Create(
            dialogs,
            themes: new ThemeCatalog(Path.Combine(folder, "Themes"))
        );
        dialogs.Preferences = async p =>
        {
            Assert.True(p.CanImport);
            Assert.False(p.RemoveThemeCommand.CanExecute(null)); // a built-in theme is selected

            await p.ImportThemeCommand.ExecuteAsync(null);
            Assert.Equal("Imported Night Owlet.", p.Message);
            Assert.Equal("Night Owlet", p.SelectedTheme!.Name);
            Assert.Equal(Color.Parse("#011627"), vm.Palette.Ground);

            Assert.True(p.RemoveThemeCommand.CanExecute(null));
            p.RemoveThemeCommand.Execute(null);
            Assert.DoesNotContain(p.Themes, t => t.Name == "Night Owlet");
            Assert.Equal("Smolt Dark", p.SelectedTheme!.Name);
            return true;
        };

        await vm.ShowPreferencesCommand.ExecuteAsync(null);

        Assert.Equal("Smolt Dark", vm.Palette.Theme.Name);
    }

    [AvaloniaFact]
    public async Task A_file_that_is_not_a_theme_is_reported_and_nothing_changes()
    {
        FakeDialogs dialogs = new() { ThemePath = Path.Combine(folder, "notes.json") };
        File.WriteAllText(dialogs.ThemePath, "these are notes");
        MainWindowViewModel vm = Create(
            dialogs,
            themes: new ThemeCatalog(Path.Combine(folder, "Themes"))
        );
        dialogs.Preferences = async p =>
        {
            await p.ImportThemeCommand.ExecuteAsync(null);
            Assert.StartsWith("This isn't valid JSON", p.Message);
            Assert.Equal(9, p.Themes.Count);
            return true;
        };

        await vm.ShowPreferencesCommand.ExecuteAsync(null);

        Assert.Equal("Smolt Dark", vm.Palette.Theme.Name);
    }

    // ---- The window ----

    [AvaloniaFact]
    public void A_light_theme_restyles_the_window_and_the_script()
    {
        MainWindow window = new();
        window.Show();
        try
        {
            window.ViewModel.SelectedDocument!.Document.Text =
                "// a comment\nlet greeting = \"hello\"\nfun greet() { return greeting }\n";
            window.ViewModel.ThemeId = "light-plus";
            Dispatcher.UIThread.RunJobs();

            Application app = Application.Current!;
            Assert.Equal(ThemeVariant.Light, app.ActualThemeVariant);
            Assert.Equal(
                Color.Parse("#FFFFFF"),
                ((ISolidColorBrush)app.Resources["GroundBrush"]!).Color
            );
            TextEditor editor = window.FindControl<TextEditor>("Editor")!;
            Assert.Equal(Color.Parse("#FFFFFF"), ((ISolidColorBrush)editor.Background!).Color);
            Assert.Equal(
                Color.Parse("#AF00DB"),
                editor.SyntaxHighlighting!.GetNamedColor("Keyword").Foreground.GetColor(null)
            );
            window.SaveScreenshotForReview("theme-light-plus.png");

            window.ViewModel.ThemeId = "monokai";
            window.ViewModel.CodeFontFamily = "Consolas";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(ThemeVariant.Dark, app.ActualThemeVariant);
            Assert.Equal("Consolas", ((FontFamily)app.Resources["CodeFont"]!).FamilyNames[0]);
            window.SaveScreenshotForReview("theme-monokai.png");
        }
        finally
        {
            window.ViewModel.ThemeId = ThemeCatalog.DefaultId;
            window.ViewModel.CodeFontFamily = null;
            Dispatcher.UIThread.RunJobs();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void The_preferences_dialog_lists_the_themes_and_fonts()
    {
        MainWindow window = new();
        window.ViewModel.FontFamilies = () => ["Cascadia Mono", "Consolas"];
        window.Show();
        PreferencesViewModel preferences = new(window.ViewModel);
        PreferencesDialog dialog = new(preferences);
        dialog.Show(window);
        try
        {
            Dispatcher.UIThread.RunJobs();
            ListBox themes = dialog.FindControl<ListBox>("ThemeList")!;
            Assert.Equal(9, themes.ItemCount);
            Assert.Equal("Smolt Dark", ((ThemeEntry)themes.SelectedItem!).Name);
            ComboBox fonts = dialog.FindControl<ComboBox>("FontList")!;
            Assert.Equal(
                [PreferencesViewModel.DefaultFont, "Cascadia Mono", "Consolas"],
                fonts.Items.Cast<string>()
            );

            themes.SelectedItem = preferences.Themes.Single(t => t.Name == "Solarized Light");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Solarized Light", window.ViewModel.Palette.Theme.Name);
            dialog.SaveScreenshotForReview("preferences.png");
        }
        finally
        {
            preferences.Revert();
            dialog.Close();
            Dispatcher.UIThread.RunJobs();
            window.Close();
        }
    }
}
