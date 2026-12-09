using Avalonia.Headless.XUnit;
using LoxEditor.Services;
using LoxEditor.ViewModels;

namespace LoxEditor.Tests;

public sealed class EditorSettingsTests : IDisposable
{
    private readonly string folder = Path.Combine(AppContext.BaseDirectory, "settings-tests", Guid.NewGuid().ToString("N"));

    public EditorSettingsTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string Script(string name, string text = "print 1;")
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static MainWindowViewModel Create(ISettingsStore settings, FakeDialogs? dialogs = null) =>
        new(dialogs ?? new FakeDialogs(), openWelcome: false, settings);

    // ---- Recent scripts ----

    [AvaloniaFact]
    public async Task Opened_scripts_are_listed_most_recent_first_without_duplicates()
    {
        MemorySettingsStore settings = new();
        MainWindowViewModel vm = Create(settings);
        string a = Script("a.lox"), b = Script("b.lox");

        await vm.OpenFileAsync(a);
        await vm.OpenFileAsync(b);
        await vm.OpenFileAsync(a);

        Assert.Equal([a, b], vm.RecentFiles.Select(r => r.Path));
        Assert.Equal("a.lox", vm.RecentFiles[0].FileName);
        Assert.Equal([a, b], settings.Current.RecentFiles);
    }

    [AvaloniaFact]
    public async Task Saving_under_a_new_name_adds_it_to_recent_scripts()
    {
        string path = Path.Combine(folder, "saved.lox");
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
            await vm.OpenFileAsync(Script($"s{i}.lox"));

        Assert.Equal(MainWindowViewModel.MaxRecentFiles, vm.RecentFiles.Count);
        Assert.Equal($"s{MainWindowViewModel.MaxRecentFiles + 2}.lox", vm.RecentFiles[0].FileName);
    }

    [AvaloniaFact]
    public async Task Opening_a_recent_script_opens_it()
    {
        MemorySettingsStore settings = new();
        settings.Save(new EditorSettings { RecentFiles = [Script("old.lox", "print 42;")] });
        MainWindowViewModel vm = Create(settings);

        await vm.OpenRecentCommand.ExecuteAsync(vm.RecentFiles[0]);

        Assert.Equal("old.lox", vm.SelectedDocument!.FileName);
        Assert.Equal("print 42;", vm.SelectedDocument.Text);
    }

    [AvaloniaFact]
    public async Task A_recent_script_that_no_longer_exists_is_removed_with_a_message()
    {
        MemorySettingsStore settings = new();
        string gone = Path.Combine(folder, "gone.lox");
        settings.Save(new EditorSettings { RecentFiles = [gone] });
        MainWindowViewModel vm = Create(settings);

        await vm.OpenRecentCommand.ExecuteAsync(vm.RecentFiles[0]);

        Assert.Empty(vm.RecentFiles);
        Assert.Empty(settings.Current.RecentFiles);
        Assert.Equal("gone.lox no longer exists, so it was removed from recent scripts", vm.Status);
    }

    [AvaloniaFact]
    public async Task Recent_scripts_can_be_cleared()
    {
        MemorySettingsStore settings = new();
        MainWindowViewModel vm = Create(settings);
        await vm.OpenFileAsync(Script("a.lox"));

        vm.ClearRecentFilesCommand.Execute(null);

        Assert.Empty(vm.RecentFiles);
        Assert.Empty(settings.Current.RecentFiles);
    }

    [AvaloniaFact]
    public async Task Opening_a_script_replaces_the_untouched_empty_untitled_one()
    {
        MainWindowViewModel vm = Create(new MemorySettingsStore());

        await vm.OpenFileAsync(Script("a.lox"));

        Assert.Equal(["a.lox"], vm.Documents.Select(d => d.FileName));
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
        Assert.Equal($"{Math.Round(vm.EditorFontSize / MainWindowViewModel.DefaultFontSize * 100)}%", vm.ZoomText);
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

        store.Save(new EditorSettings { RecentFiles = ["x.lox"], EditorFontSize = 18 });
        EditorSettings loaded = new JsonSettingsStore(path).Load();
        Assert.Equal(["x.lox"], loaded.RecentFiles);
        Assert.Equal(18, loaded.EditorFontSize);

        File.WriteAllText(path, "{ not json");
        Assert.Empty(new JsonSettingsStore(path).Load().RecentFiles);
    }
}
