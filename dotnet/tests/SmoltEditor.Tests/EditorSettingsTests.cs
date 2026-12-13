using Avalonia.Headless.XUnit;
using SmoltEditor.Services;
using SmoltEditor.ViewModels;

namespace SmoltEditor.Tests;

public sealed class EditorSettingsTests : IDisposable
{
    private readonly string folder = Path.Combine(
        AppContext.BaseDirectory,
        "settings-tests",
        Guid.NewGuid().ToString("N")
    );

    public EditorSettingsTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string Script(string name, string text = "print(1);")
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static MainWindowViewModel Create(
        ISettingsStore settings,
        FakeDialogs? dialogs = null
    ) => new(dialogs ?? new FakeDialogs(), openWelcome: false, settings);

    // ---- Recent scripts ----

    [AvaloniaFact]
    public async Task Opened_scripts_are_listed_most_recent_first_without_duplicates()
    {
        MemorySettingsStore settings = new();
        MainWindowViewModel vm = Create(settings);
        string a = Script("a.smolt"),
            b = Script("b.smolt");

        await vm.OpenFileAsync(a);
        await vm.OpenFileAsync(b);
        await vm.OpenFileAsync(a);

        Assert.Equal([a, b], vm.RecentFiles.Select(r => r.Path));
        Assert.Equal("a.smolt", vm.RecentFiles[0].FileName);
        Assert.Equal([a, b], settings.Current.RecentFiles);
    }

    [AvaloniaFact]
    public async Task Saving_under_a_new_name_adds_it_to_recent_scripts()
    {
        string path = Path.Combine(folder, "saved.smolt");
        FakeDialogs dialogs = new() { SavePath = path };
        MainWindowViewModel vm = Create(new MemorySettingsStore(), dialogs);

        await vm.SaveAsCommand.ExecuteAsync(null);

        Assert.Equal([path], vm.RecentFiles.Select(r => r.Path));
    }

    [AvaloniaFact]
    public async Task The_list_keeps_only_the_most_recent_scripts()
    {
        MainWindowViewModel vm = Create(new MemorySettingsStore());

        for (int i = 0; i < MainWindowViewModel.MaxRecentFiles + 3; i++)
            await vm.OpenFileAsync(Script($"s{i}.smolt"));

        Assert.Equal(MainWindowViewModel.MaxRecentFiles, vm.RecentFiles.Count);
        Assert.Equal(
            $"s{MainWindowViewModel.MaxRecentFiles + 2}.smolt",
            vm.RecentFiles[0].FileName
        );
    }

    [AvaloniaFact]
    public async Task Opening_a_recent_script_opens_it()
    {
        MemorySettingsStore settings = new();
        settings.Save(new EditorSettings { RecentFiles = [Script("old.smolt", "print(42);")] });
        MainWindowViewModel vm = Create(settings);

        await vm.OpenRecentCommand.ExecuteAsync(vm.RecentFiles[0]);

        Assert.Equal("old.smolt", vm.SelectedDocument!.FileName);
        Assert.Equal("print(42);", vm.SelectedDocument.Text);
    }

    [AvaloniaFact]
    public async Task A_recent_script_that_no_longer_exists_is_removed_with_a_message()
    {
        MemorySettingsStore settings = new();
        string gone = Path.Combine(folder, "gone.smolt");
        settings.Save(new EditorSettings { RecentFiles = [gone] });
        MainWindowViewModel vm = Create(settings);

        await vm.OpenRecentCommand.ExecuteAsync(vm.RecentFiles[0]);

        Assert.Empty(vm.RecentFiles);
        Assert.Empty(settings.Current.RecentFiles);
        Assert.Equal(
            "gone.smolt no longer exists, so it was removed from recent scripts",
            vm.Status
        );
    }

    [AvaloniaFact]
    public async Task Recent_scripts_can_be_cleared()
    {
        MemorySettingsStore settings = new();
        MainWindowViewModel vm = Create(settings);
        await vm.OpenFileAsync(Script("a.smolt"));

        vm.ClearRecentFilesCommand.Execute(null);

        Assert.Empty(vm.RecentFiles);
        Assert.Empty(settings.Current.RecentFiles);
    }

    [AvaloniaFact]
    public async Task Opening_a_script_replaces_the_untouched_empty_untitled_one()
    {
        MainWindowViewModel vm = Create(new MemorySettingsStore());

        await vm.OpenFileAsync(Script("a.smolt"));

        Assert.Equal(["a.smolt"], vm.Documents.Select(d => d.FileName));
    }

    // ---- Zoom ----

    [AvaloniaFact]
    public void Zooming_changes_the_editor_font_size_within_limits_and_is_remembered()
    {
        MemorySettingsStore settings = new();
        MainWindowViewModel vm = Create(settings);
        double start = vm.EditorFontSize;

        vm.ZoomInCommand.Execute(null);
        Assert.True(vm.EditorFontSize > start);
        Assert.Equal(vm.EditorFontSize, settings.Current.EditorFontSize);

        for (int i = 0; i < 50; i++)
            vm.ZoomOutCommand.Execute(null);
        Assert.Equal(MainWindowViewModel.MinFontSize, vm.EditorFontSize);

        vm.ResetZoomCommand.Execute(null);
        Assert.Equal(MainWindowViewModel.DefaultFontSize, vm.EditorFontSize);
    }

    [AvaloniaFact]
    public void Zoom_level_is_shown_only_when_not_at_the_default()
    {
        MainWindowViewModel vm = Create(new MemorySettingsStore());
        Assert.False(vm.IsZoomed);

        vm.ZoomInCommand.Execute(null);

        Assert.True(vm.IsZoomed);
        Assert.Equal(
            $"{Math.Round(vm.EditorFontSize / MainWindowViewModel.DefaultFontSize * 100)}%",
            vm.ZoomText
        );
    }

    [AvaloniaFact]
    public void Saved_zoom_is_restored()
    {
        MemorySettingsStore settings = new();
        settings.Save(new EditorSettings { EditorFontSize = 20 });

        Assert.Equal(20, Create(settings).EditorFontSize);
    }

    // ---- The settings file ----

    [Fact]
    public void Settings_file_round_trips_and_tolerates_a_missing_or_corrupt_file()
    {
        string path = Path.Combine(folder, "nested", "settings.json");
        JsonSettingsStore store = new(path);

        Assert.Equal(MainWindowViewModel.DefaultFontSize, store.Load().EditorFontSize);

        store.Save(new EditorSettings { RecentFiles = ["x.smolt"], EditorFontSize = 18 });
        EditorSettings loaded = new JsonSettingsStore(path).Load();
        Assert.Equal(["x.smolt"], loaded.RecentFiles);
        Assert.Equal(18, loaded.EditorFontSize);

        File.WriteAllText(path, "{ not json");
        Assert.Empty(new JsonSettingsStore(path).Load().RecentFiles);
    }

    [Fact]
    public void Settings_saved_before_the_rename_are_carried_over()
    {
        new JsonSettingsStore(Path.Combine(folder, "LoxEditor", "settings.json")).Save(
            new EditorSettings { RecentFiles = ["old.lox"], EditorFontSize = 20 }
        );

        EditorSettings loaded = JsonSettingsStore.ForFolder(folder).Load();

        Assert.Equal(["old.lox"], loaded.RecentFiles);
        Assert.Equal(20, loaded.EditorFontSize);
        Assert.True(File.Exists(Path.Combine(folder, "SmoltEditor", "settings.json")));
    }

    [Fact]
    public void Existing_settings_are_not_replaced_by_the_old_ones()
    {
        new JsonSettingsStore(Path.Combine(folder, "LoxEditor", "settings.json")).Save(
            new EditorSettings { EditorFontSize = 20 }
        );
        new JsonSettingsStore(Path.Combine(folder, "SmoltEditor", "settings.json")).Save(
            new EditorSettings { EditorFontSize = 16 }
        );

        Assert.Equal(16, JsonSettingsStore.ForFolder(folder).Load().EditorFontSize);
    }
}
