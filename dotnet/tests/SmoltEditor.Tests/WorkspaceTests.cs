using Avalonia.Headless.XUnit;
using SmoltEditor.Services;
using SmoltEditor.ViewModels;

namespace SmoltEditor.Tests;

/// <summary>Sessions, tabs, output navigation, files changed on disk and dropped files.</summary>
public sealed class WorkspaceTests : IDisposable
{
    private readonly string folder = Path.Combine(
        AppContext.BaseDirectory,
        "workspace-tests",
        Guid.NewGuid().ToString("N")
    );

    public WorkspaceTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string Script(string name, string text = "print(1);")
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static MainWindowViewModel Create(
        ISettingsStore? settings = null,
        FakeDialogs? dialogs = null,
        bool openWelcome = false
    ) => new(dialogs ?? new FakeDialogs(), openWelcome, settings ?? new MemorySettingsStore());

    // ---- Session ----

    [AvaloniaFact]
    public async Task Open_scripts_and_the_selected_one_are_restored_next_time()
    {
        MemorySettingsStore settings = new();
        MainWindowViewModel first = Create(settings);
        string a = Script("a.smolt"),
            b = Script("b.smolt", "print(2);");
        await first.OpenFileAsync(a);
        await first.OpenFileAsync(b);
        first.SelectedDocument = first.Documents[0];
        WindowLayout layout = new(900, 600, 10, 20, false, 180, 300);

        first.RememberSession(layout);
        MainWindowViewModel second = Create(settings, openWelcome: true);

        Assert.Equal(["a.smolt", "b.smolt"], second.Documents.Select(d => d.FileName));
        Assert.Equal("a.smolt", second.SelectedDocument!.FileName);
        Assert.False(second.SelectedDocument.IsDirty);
        Assert.Equal(layout, settings.Current.Layout);
    }

    [AvaloniaFact]
    public void Scripts_that_have_gone_are_skipped_and_an_empty_session_shows_the_welcome_script()
    {
        MemorySettingsStore settings = new();
        settings.Save(new EditorSettings { OpenFiles = [Path.Combine(folder, "gone.smolt")] });

        MainWindowViewModel vm = Create(settings, openWelcome: true);

        Assert.Equal(["welcome.smolt"], vm.Documents.Select(d => d.FileName));
    }

    [AvaloniaFact]
    public void Unsaved_new_scripts_are_not_part_of_the_session()
    {
        MemorySettingsStore settings = new();
        MainWindowViewModel vm = Create(settings);
        vm.SelectedDocument!.Document.Text = "print(1);";

        vm.RememberSession(null);

        Assert.Empty(settings.Current.OpenFiles);
    }

    // ---- Tabs ----

    [AvaloniaFact]
    public void Next_and_previous_document_cycle_through_the_tabs()
    {
        MainWindowViewModel vm = Create();
        vm.NewDocumentCommand.Execute(null);
        vm.NewDocumentCommand.Execute(null);
        vm.SelectedDocument = vm.Documents[0];

        vm.NextDocumentCommand.Execute(null);
        Assert.Same(vm.Documents[1], vm.SelectedDocument);

        vm.PreviousDocumentCommand.Execute(null);
        vm.PreviousDocumentCommand.Execute(null);
        Assert.Same(vm.Documents[2], vm.SelectedDocument);
    }

    // ---- Output ----

    [AvaloniaFact]
    public async Task Clicking_a_runtime_error_in_the_output_goes_to_its_line()
    {
        MainWindowViewModel vm = Create();
        vm.SelectedDocument!.Document.Text = "print(1);\nprint(2);\nprint(missing);";
        await vm.RunCommand.ExecuteAsync(null);
        List<(int, int)> targets = [];
        vm.NavigateRequested += (line, column) => targets.Add((line, column));

        OutputLine message = vm.Output.First(l => l.Text.Contains("Undefined variable"));
        OutputLine location = vm.Output.First(l => l.Text == "[line 3]");
        vm.GoToOutputLineCommand.Execute(message);
        vm.GoToOutputLineCommand.Execute(location);

        Assert.Equal([(3, 1), (3, 1)], targets);
        Assert.Equal(3, location.SourceLine);
    }

    [AvaloniaFact]
    public void Syntax_errors_in_the_output_know_their_line_and_program_output_does_not()
    {
        Assert.Equal(
            4,
            new OutputLine("[line 4] Error at 'x': Expect ';'.", OutputKind.Error).SourceLine
        );
        Assert.Null(new OutputLine("[line 4]", OutputKind.Program).SourceLine);
    }

    // ---- Files changed on disk ----

    [AvaloniaFact]
    public async Task A_script_changed_on_disk_reloads_when_it_has_no_unsaved_edits()
    {
        FakeDialogs dialogs = new();
        MainWindowViewModel vm = Create(dialogs: dialogs);
        string path = Script("a.smolt", "print(1);");
        await vm.OpenFileAsync(path);

        File.WriteAllText(path, "print(2);");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        await vm.CheckForExternalChangesAsync();

        Assert.Equal("print(2);", vm.SelectedDocument!.Text);
        Assert.False(vm.SelectedDocument.IsDirty);
        Assert.Equal(0, dialogs.Confirmations);
        Assert.Equal("Reloaded a.smolt, which changed on disk", vm.Status);
    }

    [AvaloniaFact]
    public async Task A_script_with_unsaved_edits_asks_before_reloading()
    {
        FakeDialogs dialogs = new() { ConfirmAnswer = false };
        MainWindowViewModel vm = Create(dialogs: dialogs);
        string path = Script("a.smolt", "print(1);");
        await vm.OpenFileAsync(path);
        vm.SelectedDocument!.Document.Text = "print(1); // mine";

        File.WriteAllText(path, "print(2);");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        await vm.CheckForExternalChangesAsync();
        await vm.CheckForExternalChangesAsync(); // asks once per change, not on every check

        Assert.Equal(1, dialogs.Confirmations);
        Assert.Equal("print(1); // mine", vm.SelectedDocument.Text);

        dialogs.ConfirmAnswer = true;
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(2));
        await vm.CheckForExternalChangesAsync();

        Assert.Equal("print(2);", vm.SelectedDocument.Text);
    }

    [AvaloniaFact]
    public async Task Saving_does_not_count_as_an_outside_change()
    {
        FakeDialogs dialogs = new();
        MainWindowViewModel vm = Create(dialogs: dialogs);
        await vm.OpenFileAsync(Script("a.smolt"));
        vm.SelectedDocument!.Document.Text = "print(3);";

        await vm.SaveCommand.ExecuteAsync(null);
        await vm.CheckForExternalChangesAsync();

        Assert.Equal(0, dialogs.Confirmations);
        Assert.Equal("Saved a.smolt", vm.Status);
    }

    [AvaloniaFact]
    public async Task A_deleted_script_is_marked_unsaved_so_it_is_not_lost()
    {
        MainWindowViewModel vm = Create();
        string path = Script("a.smolt");
        await vm.OpenFileAsync(path);

        File.Delete(path);
        await vm.CheckForExternalChangesAsync();

        Assert.True(vm.SelectedDocument!.IsDirty);
        Assert.Equal("a.smolt was deleted outside the editor; save it to keep it", vm.Status);
    }

    // ---- Dropped files ----

    [AvaloniaFact]
    public async Task Dropped_files_open_and_folders_are_ignored()
    {
        MainWindowViewModel vm = Create();
        string a = Script("a.smolt"),
            b = Script("notes.txt", "hello");

        await vm.OpenFilesAsync([a, folder, b]);

        Assert.Equal(["a.smolt", "notes.txt"], vm.Documents.Select(d => d.FileName));
    }
}
