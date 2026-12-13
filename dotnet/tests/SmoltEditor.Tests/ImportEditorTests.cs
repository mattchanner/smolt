using Avalonia.Headless.XUnit;
using SmoltEditor.ViewModels;

namespace SmoltEditor.Tests;

/// <summary>Scripts that import other files: problems, navigation and running.</summary>
public sealed class ImportEditorTests : IDisposable
{
    private readonly string folder = Path.Combine(
        Path.GetTempPath(),
        $"smolt-import-{Guid.NewGuid():N}"
    );

    public ImportEditorTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string Write(string name, string text)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    private async Task<MainWindowViewModel> OpenAsync(string name, string text)
    {
        MainWindowViewModel vm = new(new FakeDialogs(), openWelcome: false);
        await vm.OpenFileAsync(Write(name, text));
        await vm.AnalyzeAsync();
        return vm;
    }

    [AvaloniaFact]
    public async Task A_missing_import_is_a_problem_underlined_in_the_script()
    {
        MainWindowViewModel vm = await OpenAsync(
            "main.smolt",
            "import \"nowhere.smolt\" as nowhere;"
        );

        ProblemItem problem = Assert.Single(vm.Problems);
        Assert.Equal("Can't find 'nowhere.smolt'.", problem.Message);
        Assert.Single(vm.EditorDiagnostics);
    }

    [AvaloniaFact]
    public async Task Go_to_definition_opens_the_imported_file()
    {
        Write("shapes.smolt", "let sides = 4;\nfun square(n) { return n * n; }");
        MainWindowViewModel vm = await OpenAsync(
            "main.smolt",
            "import \"shapes.smolt\" as shapes;\nprint(shapes.square(2));"
        );
        (int Line, int Column)? target = null;
        vm.NavigateRequested += (line, column) => target = (line, column);
        vm.CaretLine = 2;
        vm.CaretColumn = 15;

        await vm.GoToDefinitionCommand.ExecuteAsync(null);

        Assert.Equal("shapes.smolt", vm.SelectedDocument!.FileName);
        Assert.Equal((2, 5), target);
    }

    [AvaloniaFact]
    public async Task Completion_sees_unsaved_changes_in_an_open_imported_file()
    {
        string shapes = Write("shapes.smolt", "let sides = 4;");
        MainWindowViewModel vm = new(new FakeDialogs(), openWelcome: false);
        await vm.OpenFileAsync(shapes);
        vm.SelectedDocument!.Document.Text = "let sides = 4;\nlet colour = \"red\";";
        await vm.OpenFileAsync(Write("main.smolt", "import \"shapes.smolt\" as shapes;\nshapes."));

        string[] labels = vm.GetCompletions(2, 8).Items.Select(i => i.Label).ToArray();

        Assert.Equal(["colour", "sides"], labels);
    }

    [AvaloniaFact]
    public async Task An_error_in_imported_code_is_listed_with_its_file_and_opens_it()
    {
        Write("maths.smolt", "fun half(n) {\n  return n / 2;\n}");
        MainWindowViewModel vm = await OpenAsync(
            "main.smolt",
            "import \"maths.smolt\" as maths;\nprint(maths.half(\"ten\"));"
        );

        await vm.RunCommand.ExecuteAsync(null);

        ProblemItem problem = Assert.Single(vm.Problems);
        Assert.Equal("maths.smolt, Ln 2, Col 12", problem.Location);
        Assert.Empty(vm.EditorDiagnostics);

        (int Line, int Column)? target = null;
        vm.NavigateRequested += (line, column) => target = (line, column);
        await vm.GoToProblemCommand.ExecuteAsync(problem);

        Assert.Equal("maths.smolt", vm.SelectedDocument!.FileName);
        Assert.Equal((2, 12), target);
    }
}
