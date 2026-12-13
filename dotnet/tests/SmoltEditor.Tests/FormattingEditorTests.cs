using Avalonia.Headless.XUnit;
using SmoltEditor.Services;
using SmoltEditor.ViewModels;

namespace SmoltEditor.Tests;

/// <summary>Edit > Format document, and Format on save.</summary>
public sealed class FormattingEditorTests : IDisposable
{
    private readonly string folder = Path.Combine(
        AppContext.BaseDirectory,
        "formatting-tests",
        Guid.NewGuid().ToString("N")
    );

    public FormattingEditorTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static MainWindowViewModel Create(
        string text,
        ISettingsStore? settings = null,
        FakeDialogs? dialogs = null
    )
    {
        MainWindowViewModel vm = new(
            dialogs ?? new FakeDialogs(),
            openWelcome: false,
            settings ?? new MemorySettingsStore()
        );
        vm.SelectedDocument!.Document.Text = text;
        return vm;
    }

    [AvaloniaFact]
    public void Format_document_formats_the_script_as_one_undo_step()
    {
        MainWindowViewModel vm = Create("fun f(){\nreturn 1+2}");

        vm.FormatDocumentCommand.Execute(null);

        Assert.Equal("fun f() {\n    return 1 + 2 }\n", vm.SelectedDocument!.Text);
        Assert.StartsWith("Formatted ", vm.Status);
        vm.SelectedDocument.Document.UndoStack.Undo();
        Assert.Equal("fun f(){\nreturn 1+2}", vm.SelectedDocument.Text);
    }

    [AvaloniaFact]
    public void Format_document_keeps_the_caret_by_the_same_token()
    {
        MainWindowViewModel vm = Create("let x=1\nprint(  x+2)");
        (int Line, int Column)? moved = null;
        vm.NavigateRequested += (line, column) => moved = (line, column);
        vm.CaretLine = 2;
        vm.CaretColumn = 9; // just before the x

        vm.FormatDocumentCommand.Execute(null);

        Assert.Equal("let x = 1\nprint(x + 2)\n", vm.SelectedDocument!.Text);
        Assert.Equal((2, 7), moved);
    }

    [AvaloniaFact]
    public void Format_document_says_when_there_is_nothing_to_do_or_it_cant()
    {
        MainWindowViewModel vm = Create("let x = 1\n");
        vm.FormatDocumentCommand.Execute(null);
        Assert.EndsWith("is already formatted.", vm.Status);

        vm.SelectedDocument!.Document.Text = "fun f( {";
        vm.FormatDocumentCommand.Execute(null);
        Assert.EndsWith("until its syntax errors are fixed.", vm.Status);
        Assert.Equal("fun f( {", vm.SelectedDocument.Text);
    }

    [AvaloniaFact]
    public async Task Format_document_is_only_for_scripts()
    {
        string notes = Path.Combine(folder, "notes.txt");
        File.WriteAllText(notes, "let x=1");
        MainWindowViewModel vm = Create("");

        await vm.OpenFileAsync(notes);

        Assert.False(vm.FormatDocumentCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Format_on_save_formats_a_script_before_writing_it()
    {
        string path = Path.Combine(folder, "a.smolt");
        File.WriteAllText(path, "print(1)");
        MemorySettingsStore settings = new();
        MainWindowViewModel vm = Create("", settings);
        vm.FormatOnSave = true;
        await vm.OpenFileAsync(path);
        vm.SelectedDocument!.Document.Text = "let x=1";

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal("let x = 1\n", File.ReadAllText(path));
        Assert.True(settings.Current.FormatOnSave);
    }

    [AvaloniaFact]
    public async Task Without_format_on_save_a_script_is_saved_as_written()
    {
        string path = Path.Combine(folder, "a.smolt");
        File.WriteAllText(path, "print(1)");
        MainWindowViewModel vm = Create("");
        await vm.OpenFileAsync(path);
        vm.SelectedDocument!.Document.Text = "let x=1";

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal("let x=1", File.ReadAllText(path));
    }

    [AvaloniaFact]
    public async Task Format_on_save_is_a_preference_that_cancel_puts_back()
    {
        FakeDialogs dialogs = new();
        MainWindowViewModel vm = Create("", dialogs: dialogs);
        dialogs.Preferences = p =>
        {
            p.FormatOnSave = true;
            Assert.True(vm.FormatOnSave);
            return Task.FromResult(false);
        };

        await vm.ShowPreferencesCommand.ExecuteAsync(null);

        Assert.False(vm.FormatOnSave);
    }

    [Theory]
    [InlineData("a+b", 1, "a + b", 1)] // after a token: stays after it
    [InlineData("a+b", 2, "a + b", 3)]
    [InlineData("a   +b", 2, "a + b", 2)] // in spaces: the start of the next token
    [InlineData("x\n\n\ny", 3, "x\n\ny", 3)]
    [InlineData("", 0, "", 0)]
    public void The_caret_keeps_its_place_among_the_tokens(
        string before,
        int offset,
        string after,
        int expected
    )
    {
        Assert.Equal(expected, MainWindowViewModel.CaretAfterFormatting(before, offset, after));
    }
}
