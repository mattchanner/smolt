using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Smolt.Tooling;
using SmoltEditor.ViewModels;
using SmoltEditor.Views;

namespace SmoltEditor.Tests;

public class QuickFixEditorTests
{
    private static async Task<MainWindowViewModel> AnalysedAsync(string source)
    {
        MainWindowViewModel vm = new(new FakeDialogs(), openWelcome: false);
        vm.SelectedDocument!.Document.Text = source;
        await vm.AnalyzeAsync();
        return vm;
    }

    [AvaloniaFact]
    public async Task A_misspelt_name_is_a_problem_with_fixes()
    {
        MainWindowViewModel vm = await AnalysedAsync("let count = 1;\nprint(cuont);");

        ProblemItem problem = Assert.Single(vm.Problems);
        Assert.Equal("'cuont' isn't declared anywhere.", problem.Message);
        Assert.True(problem.HasFixes);
        Assert.Equal(["Change to 'count'"], problem.AvailableFixes.Select(f => f.Title));
    }

    [AvaloniaFact]
    public async Task Applying_a_fix_edits_the_script_as_one_undo_step()
    {
        MainWindowViewModel vm = await AnalysedAsync("let count = 1;\nprint(cuont);");
        CodeFix fix = vm.FixesAt(2, 7).First(f => f.Title == "Change to 'count'");

        vm.ApplyFixCommand.Execute(fix);

        Assert.Equal("let count = 1;\nprint(count);", vm.SelectedDocument!.Text);
        vm.SelectedDocument.Document.UndoStack.Undo();
        Assert.Equal("let count = 1;\nprint(cuont);", vm.SelectedDocument.Text);
    }

    [AvaloniaFact]
    public async Task Fixes_at_the_caret_prefer_the_problem_under_it()
    {
        MainWindowViewModel vm = await AnalysedAsync(
            "let alpha = 1;\nlet beta = 2;\nprint(alpah + bteta);"
        );

        Assert.Equal(["Change to 'beta'"], vm.FixesAt(3, 16).Select(f => f.Title));
        Assert.Equal(
            ["Change to 'alpha'", "Change to 'beta'"],
            vm.FixesAt(3, 1).Select(f => f.Title)
        );
        Assert.Empty(vm.FixesAt(1, 1));
    }

    [AvaloniaFact]
    public async Task A_fix_that_adds_a_line_uses_the_script_line_endings()
    {
        MainWindowViewModel vm = await AnalysedAsync("fun f() {\r\n  print(1);\r\nprint(2);");
        CodeFix fix = Assert.Single(vm.FixesAt(1, 9));

        vm.ApplyFixCommand.Execute(fix);

        Assert.Equal("fun f() {\r\n  print(1);\r\n}\r\nprint(2);", vm.SelectedDocument!.Text);
    }

    [AvaloniaFact]
    public async Task The_welcome_script_has_no_problems()
    {
        MainWindowViewModel vm = new(new FakeDialogs());

        await vm.AnalyzeAsync();

        Assert.Empty(vm.Problems);
    }

    [AvaloniaFact]
    public void The_fix_menu_lists_each_fix()
    {
        MainWindow window = new()
        {
            DataContext = new MainWindowViewModel(new FakeDialogs(), openWelcome: false),
        };
        CodeFix[] fixes = [new("Add ';'", []), new("Change to 'count'", [])];

        ContextMenu menu = window.FixMenu(fixes);

        Assert.Equal(
            ["Add ';'", "Change to 'count'"],
            menu.ItemsSource!.Cast<MenuItem>().Select(i => i.Header)
        );
    }
}
