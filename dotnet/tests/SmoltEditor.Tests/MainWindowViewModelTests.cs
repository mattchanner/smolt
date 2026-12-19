using Avalonia.Headless.XUnit;
using Smolt.Tooling;
using SmoltEditor.ViewModels;

namespace SmoltEditor.Tests;

public class MainWindowViewModelTests
{
    private static MainWindowViewModel CreateWithScript(string source, FakeDialogs? dialogs = null)
    {
        MainWindowViewModel vm = new(dialogs ?? new FakeDialogs(), openWelcome: false);
        vm.SelectedDocument!.Document.Text = source;
        return vm;
    }

    private static string[] ProgramOutput(MainWindowViewModel vm) =>
        vm.Output.Where(l => l.Kind == OutputKind.Program).Select(l => l.Text).ToArray();

    [AvaloniaFact]
    public void Starts_with_the_welcome_script()
    {
        MainWindowViewModel vm = new(new FakeDialogs());

        Assert.Equal("welcome.smolt", vm.SelectedDocument!.FileName);
        Assert.Contains("class Circle", vm.SelectedDocument.Text);
    }

    [AvaloniaFact]
    public async Task Welcome_script_runs_without_errors()
    {
        MainWindowViewModel vm = new(new FakeDialogs());

        await vm.RunCommand.ExecuteAsync(null);

        Assert.Empty(vm.Problems);
        string[] output = ProgramOutput(vm);
        Assert.Equal("--- Statements ---", output[0]);
        Assert.Contains("--- Values ---", output);
        Assert.Contains("[1, 4, 9, 16, 25, 36]", output); // lambdas and lists
        Assert.Contains("Circle with area 7.07", output); // classes and inheritance
        Assert.Contains("fib(25) = 75025", output);
        Assert.StartsWith("Finished in", vm.Status);
    }

    [AvaloniaFact]
    public async Task Run_shows_program_output()
    {
        MainWindowViewModel vm = CreateWithScript("print(1 + 2); print(\"hi\");");

        await vm.RunCommand.ExecuteAsync(null);

        Assert.Equal(["3", "hi"], ProgramOutput(vm));
        Assert.False(vm.IsRunning);
    }

    [AvaloniaFact]
    public async Task A_run_may_send_requests_as_the_command_line_does()
    {
        // Nothing listens there; what matters is that the request was tried, not refused.
        MainWindowViewModel vm = CreateWithScript(
            "try {\n    Http.delete(\"http://127.0.0.1:9/\", { timeout: 0.5 })\n} catch (e) {\n    print(e.kind)\n}"
        );

        await vm.RunCommand.ExecuteAsync(null);

        Assert.Equal(["module"], ProgramOutput(vm));
    }

    [AvaloniaFact]
    public async Task Runtime_error_is_shown_in_output_and_problems()
    {
        MainWindowViewModel vm = CreateWithScript("print(1);\nprint(missing);");

        await vm.RunCommand.ExecuteAsync(null);

        Assert.Contains(vm.Output, l =>
            l.Kind == OutputKind.Error && l.Text.Contains("Undefined variable 'missing'")
        );
        ProblemItem problem = Assert.Single(vm.Problems);
        Assert.True(problem.IsRuntime);
        Assert.Equal(2, problem.Diagnostic.Line);
        Assert.Equal("Finished with 1 error", vm.Status);
    }

    [AvaloniaFact]
    public async Task Runtime_problems_clear_after_the_script_is_edited()
    {
        MainWindowViewModel vm = CreateWithScript("print(missing);");
        await vm.RunCommand.ExecuteAsync(null);

        vm.SelectedDocument!.Document.Insert(0, "let missing = 1;\n");
        await vm.AnalyzeAsync();

        Assert.Empty(vm.Problems);
    }

    [AvaloniaFact]
    public async Task Stop_cancels_a_running_script()
    {
        MainWindowViewModel vm = CreateWithScript("while (true) {}");

        Task run = vm.RunCommand.ExecuteAsync(null);
        Assert.True(vm.IsRunning);
        vm.StopCommand.Execute(null);
        await run;

        Assert.False(vm.IsRunning);
        Assert.StartsWith("Stopped after", vm.Status);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (int i = 0; i < 500 && !condition(); i++)
            await Task.Delay(10);

        Assert.True(condition(), "timed out waiting");
    }

    [AvaloniaFact]
    public async Task Input_is_typed_in_the_output_panel()
    {
        MainWindowViewModel vm = CreateWithScript(
            "print(\"start\");\nlet name = input(\"Name? \");\nprint(\"Hi \" + name);"
        );

        Task run = vm.RunCommand.ExecuteAsync(null);
        await WaitUntil(() => vm.IsWaitingForInput);

        Assert.Equal("Name? ", vm.InputPrompt);
        Assert.Equal(["start"], ProgramOutput(vm));

        vm.InputText = "Ada";
        vm.SubmitInputCommand.Execute(null);
        await run;

        Assert.False(vm.IsWaitingForInput);
        Assert.Equal("", vm.InputText);
        Assert.Equal(["start", "Name? Ada", "Hi Ada"], ProgramOutput(vm));
        Assert.StartsWith("Finished in", vm.Status);
    }

    [AvaloniaFact]
    public async Task Stop_while_waiting_for_input_stops_the_script()
    {
        MainWindowViewModel vm = CreateWithScript("let a = input();\nprint(\"never\");");

        Task run = vm.RunCommand.ExecuteAsync(null);
        await WaitUntil(() => vm.IsWaitingForInput);
        vm.StopCommand.Execute(null);
        await run;

        Assert.False(vm.IsWaitingForInput);
        Assert.Empty(ProgramOutput(vm));
        Assert.StartsWith("Stopped after", vm.Status);
    }

    [AvaloniaFact]
    public async Task Files_are_relative_to_the_saved_script()
    {
        string folder = Path.Combine(
            AppContext.BaseDirectory,
            "relative-files",
            Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "data.txt"), "from disk");
            string script = Path.Combine(folder, "script.smolt");
            File.WriteAllText(script, "print(File.read(\"data.txt\"));");

            MainWindowViewModel vm = new(new FakeDialogs(), openWelcome: false);
            await vm.OpenFilesAsync([script]);
            await vm.RunCommand.ExecuteAsync(null);

            Assert.Equal(["from disk"], ProgramOutput(vm));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task Output_is_capped()
    {
        MainWindowViewModel vm = CreateWithScript("for (let i = 0; i < 20000; i++) print(i);");

        await vm.RunCommand.ExecuteAsync(null);

        Assert.True(vm.Output.Count <= MainWindowViewModel.MaxOutputLines);
        Assert.Contains(vm.Output, l => l.Text == "19999");
    }

    [AvaloniaFact]
    public async Task Analysis_reports_syntax_errors_and_lists_the_scripts_declarations()
    {
        MainWindowViewModel vm = CreateWithScript("fun greet(name) { print(name); }\nlet = 2;");

        await vm.AnalyzeAsync();

        ProblemItem problem = Assert.Single(vm.Problems);
        Assert.Equal("Syntax", problem.Source);
        Assert.Equal("Ln 2, Col 5", problem.Location);
        ModuleEntry function = Assert.Single(vm.ScriptEntries);
        Assert.Equal("greet", function.Name);
        Assert.Equal("(name)", function.Detail);
        Assert.Equal(ModuleItemKind.Function, function.Kind);
        Assert.Equal(1, function.Line);
    }

    private const string Shapes =
        "let count = 1;\nclass Shape {\n  area() {\n    return 0;\n  }\n}\nprint(count);";

    [AvaloniaFact]
    public async Task The_modules_panel_follows_the_caret_in_the_script()
    {
        MainWindowViewModel vm = CreateWithScript(Shapes);
        await vm.AnalyzeAsync();

        vm.CaretLine = 4;
        Assert.Equal("area", vm.CurrentModuleEntry?.Name);

        vm.CaretLine = 1;
        Assert.Equal("count", vm.CurrentModuleEntry?.Name);

        vm.CaretLine = 7;
        Assert.Null(vm.CurrentModuleEntry);
    }

    [AvaloniaFact]
    public async Task Script_entries_nest_and_go_to_their_declarations()
    {
        MainWindowViewModel vm = CreateWithScript(Shapes);
        await vm.AnalyzeAsync();
        (int Line, int Column)? target = null;
        vm.NavigateRequested += (line, column) => target = (line, column);

        ModuleEntry area = vm.ScriptEntries[1].Children.Single();
        await vm.GoToModuleEntryCommand.ExecuteAsync(area);

        Assert.Equal(["count", "Shape"], vm.ScriptEntries.Select(e => e.Name));
        Assert.Equal((3, 3), target);
    }

    [AvaloniaFact]
    public async Task The_modules_panel_lists_the_built_ins_with_help_and_keeps_what_was_expanded()
    {
        MainWindowViewModel vm = CreateWithScript("let x = 1;");
        await vm.AnalyzeAsync();

        ModuleEntry http = vm
            .Modules.Single(m => m.Kind == ModuleItemKind.Section)
            .Children.Single(m => m.Name == "Http");
        Assert.False(http.IsExpanded);
        ModuleEntry get = http.Children.Single(m => m.Name == "get");
        Assert.True(get.HasHelp);
        Assert.Equal("Http.get(url)\nHttp.get(url, options)", get.Usage);
        Assert.True(get.HasReturns);

        http.IsExpanded = true;
        vm.SelectedDocument!.Document.Text = "let y = 2;";
        await vm.AnalyzeAsync();

        Assert.True(
            vm.Modules.Single(m => m.Kind == ModuleItemKind.Section)
                .Children.Single(m => m.Name == "Http")
                .IsExpanded
        );
        Assert.Equal(["y"], vm.ScriptEntries.Select(e => e.Name));
    }

    [AvaloniaFact]
    public async Task An_imported_scripts_declaration_opens_that_file()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"smolt-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        string main = Path.Combine(folder, "main.smolt");
        string library = Path.Combine(folder, "library.smolt");
        await File.WriteAllTextAsync(
            main,
            "import \"library.smolt\" as library;\nprint(library.twice(2));"
        );
        await File.WriteAllTextAsync(library, "let unused = 0;\nfun twice(n) { return n * 2; }");
        MainWindowViewModel vm = new(new FakeDialogs(), openWelcome: false);
        try
        {
            await vm.OpenFileAsync(main);
            await vm.AnalyzeAsync();
            (int Line, int Column)? target = null;
            vm.NavigateRequested += (line, column) => target = (line, column);

            ModuleEntry imported = vm.Modules.Single(m => m.Name == "library");
            Assert.Equal(["unused", "twice"], imported.Children.Select(e => e.Name));
            await vm.GoToModuleEntryCommand.ExecuteAsync(imported.Children[1]);

            Assert.Equal(library, vm.SelectedDocument!.FilePath);
            Assert.Equal((2, 5), target);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task Variables_show_the_scripts_values_after_a_run()
    {
        MainWindowViewModel vm = CreateWithScript("let xs = [1, 2];\nlet name = \"Ada\";");
        Assert.Empty(vm.Variables);

        await vm.RunCommand.ExecuteAsync(null);

        Assert.Equal(["xs", "name"], vm.Variables.Select(v => v.Name));
        Assert.Equal(["[0]", "[1]"], vm.Variables[0].Children.Select(c => c.Name));
        Assert.Equal($"After running {vm.SelectedDocument!.FileName}", vm.VariablesNote);
    }

    [AvaloniaFact]
    public async Task Variables_after_a_runtime_error_are_those_at_the_error()
    {
        MainWindowViewModel vm = CreateWithScript(
            "let i = 0;\nwhile (true) {\n  i++;\n  if (i == 3) print(nil + 1);\n}"
        );

        await vm.RunCommand.ExecuteAsync(null);

        Assert.Equal("3", Assert.Single(vm.Variables).Value);
        Assert.Equal("When the error on line 4 stopped the script", vm.VariablesNote);
    }

    [AvaloniaFact]
    public async Task Variables_are_cleared_when_a_run_starts()
    {
        MainWindowViewModel vm = CreateWithScript("let a = 1;");
        await vm.RunCommand.ExecuteAsync(null);
        vm.SelectedDocument!.Document.Text = "let b = input();";

        Task run = vm.RunCommand.ExecuteAsync(null);
        Assert.Empty(vm.Variables);
        vm.StopCommand.Execute(null);
        await run;

        Assert.Equal("When the script was stopped", vm.VariablesNote);
    }

    [AvaloniaFact]
    public async Task Problems_header_counts_problems()
    {
        MainWindowViewModel vm = CreateWithScript("let = 1;");

        await vm.AnalyzeAsync();

        Assert.Equal("Problems (1)", vm.ProblemsHeader);
    }

    [AvaloniaFact]
    public void Go_to_problem_requests_navigation()
    {
        MainWindowViewModel vm = CreateWithScript("");
        (int Line, int Column)? target = null;
        vm.NavigateRequested += (line, column) => target = (line, column);

        vm.GoToProblemCommand.Execute(
            new ProblemItem(new Smolt.Diagnostic(Smolt.DiagnosticKind.Syntax, 3, 7, 1, "x"))
        );

        Assert.Equal((3, 7), target);
    }

    [AvaloniaFact]
    public async Task Save_writes_the_file_and_clears_dirty_flag()
    {
        string path = Path.Combine(Path.GetTempPath(), $"smolt-test-{Guid.NewGuid():N}.smolt");
        FakeDialogs dialogs = new() { SavePath = path };
        MainWindowViewModel vm = CreateWithScript("print(1);", dialogs);
        try
        {
            Assert.True(vm.SelectedDocument!.IsDirty);

            await vm.SaveCommand.ExecuteAsync(null);

            Assert.Equal("print(1);", await File.ReadAllTextAsync(path));
            Assert.False(vm.SelectedDocument.IsDirty);
            Assert.Equal(Path.GetFileName(path), vm.SelectedDocument.FileName);
            Assert.Equal($"{Path.GetFileName(path)} - Smolt Editor", vm.WindowTitle);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public async Task Open_adds_a_document_and_reopening_selects_it()
    {
        string path = Path.Combine(Path.GetTempPath(), $"smolt-test-{Guid.NewGuid():N}.smolt");
        await File.WriteAllTextAsync(path, "print(42);");
        FakeDialogs dialogs = new() { OpenPath = path };
        MainWindowViewModel vm = new(dialogs, openWelcome: false);
        try
        {
            await vm.OpenCommand.ExecuteAsync(null);
            await vm.OpenCommand.ExecuteAsync(null);

            // The opened script replaces the empty untitled one, and opening it again reuses its tab.
            Assert.Single(vm.Documents);
            Assert.Equal("print(42);", vm.SelectedDocument!.Text);
            Assert.False(vm.SelectedDocument.IsDirty);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public async Task Closing_a_dirty_document_asks_first_and_can_be_cancelled()
    {
        FakeDialogs dialogs = new() { UnsavedChoice = Services.UnsavedChangesChoice.Cancel };
        MainWindowViewModel vm = CreateWithScript("print(1);", dialogs);

        await vm.CloseDocumentCommand.ExecuteAsync(vm.SelectedDocument);

        Assert.Equal(1, dialogs.UnsavedPrompts);
        Assert.Equal("print(1);", vm.SelectedDocument!.Text);
    }

    [AvaloniaFact]
    public async Task Closing_the_last_document_opens_an_empty_one()
    {
        FakeDialogs dialogs = new() { UnsavedChoice = Services.UnsavedChangesChoice.Discard };
        MainWindowViewModel vm = CreateWithScript("print(1);", dialogs);

        await vm.CloseDocumentCommand.ExecuteAsync(vm.SelectedDocument);

        DocumentViewModel remaining = Assert.Single(vm.Documents);
        Assert.Equal("", remaining.Text);
    }

    [AvaloniaFact]
    public void Completions_come_from_the_current_text()
    {
        MainWindowViewModel vm = CreateWithScript("let total = 1;\nprint(to)");

        Smolt.Tooling.CompletionResult result = vm.GetCompletions(2, 9);

        Assert.Contains(result.Items, i => i.Label == "total");
        Assert.Equal(7, result.ReplaceStartColumn);
    }

    [AvaloniaFact]
    public void Hover_uses_the_current_text_even_before_analysis()
    {
        MainWindowViewModel vm = CreateWithScript("fun fib(n) { return n; }\nprint(fib(1));");

        Assert.Equal("fun fib(n)", vm.GetHover(2, 8)?.Title);
    }

    [AvaloniaFact]
    public async Task Caret_symbol_describes_the_name_at_the_caret()
    {
        MainWindowViewModel vm = CreateWithScript("fun fib(n) { return n; }\nprint(fib(1));");
        await vm.AnalyzeAsync();

        vm.CaretLine = 2;
        vm.CaretColumn = 10; // just after "fib"

        Assert.Equal("fun fib(n)", vm.CaretSymbol);
    }

    [AvaloniaFact]
    public void Go_to_definition_navigates_to_the_declaration()
    {
        MainWindowViewModel vm = CreateWithScript("let answer = 42;\nprint(answer);");
        (int Line, int Column)? target = null;
        vm.NavigateRequested += (line, column) => target = (line, column);
        vm.CaretLine = 2;
        vm.CaretColumn = 8;

        vm.GoToDefinitionCommand.Execute(null);

        Assert.Equal((1, 5), target);
    }

    [AvaloniaFact]
    public void Go_to_definition_on_a_builtin_says_so()
    {
        MainWindowViewModel vm = CreateWithScript("print(clock());");
        vm.CaretLine = 1;
        vm.CaretColumn = 8;

        vm.GoToDefinitionCommand.Execute(null);

        Assert.Equal("No declaration found at the caret", vm.Status);
    }

    // ---- References and rename ----

    [AvaloniaFact]
    public void Find_references_lists_every_use_and_shows_the_panel()
    {
        MainWindowViewModel vm = CreateWithScript(
            "let total = 1;\ntotal = total + 2;\nprint(total);"
        );
        vm.CaretLine = 3;
        vm.CaretColumn = 8;

        vm.FindReferencesCommand.Execute(null);

        Assert.Equal(
            [(1, 5), (2, 1), (2, 9), (3, 7)],
            vm.References.Select(r => (r.Line, r.Column))
        );
        Assert.Equal("print(total);", vm.References[3].Preview);
        Assert.Equal(MainWindowViewModel.ReferencesPanel, vm.SelectedPanel);
        Assert.Equal("References (4)", vm.ReferencesHeader);
    }

    [AvaloniaFact]
    public void Choosing_a_reference_navigates_to_it()
    {
        MainWindowViewModel vm = CreateWithScript("let a = 1;\nprint(a);");
        vm.CaretLine = 2;
        vm.CaretColumn = 7;
        vm.FindReferencesCommand.Execute(null);
        (int, int)? target = null;
        vm.NavigateRequested += (line, column) => target = (line, column);

        vm.GoToReferenceCommand.Execute(vm.References[0]);

        Assert.Equal((1, 5), target);
    }

    [AvaloniaFact]
    public async Task Rename_replaces_every_occurrence_as_one_undo_step()
    {
        FakeDialogs dialogs = new() { PromptAnswer = "sum" };
        MainWindowViewModel vm = CreateWithScript("let total = 1;\nprint(total + total);", dialogs);
        vm.CaretLine = 1;
        vm.CaretColumn = 6;

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Equal("total", dialogs.LastPromptDefault);
        Assert.Equal("let sum = 1;\nprint(sum + sum);", vm.SelectedDocument!.Text);
        Assert.Equal("Renamed 3 occurrences of 'total' to 'sum'", vm.Status);

        vm.SelectedDocument.Document.UndoStack.Undo();
        Assert.Equal("let total = 1;\nprint(total + total);", vm.SelectedDocument.Text);
    }

    [AvaloniaFact]
    public async Task Rename_to_a_keyword_reports_why_and_changes_nothing()
    {
        FakeDialogs dialogs = new() { PromptAnswer = "while" };
        MainWindowViewModel vm = CreateWithScript("let a = 1;", dialogs);
        vm.CaretLine = 1;
        vm.CaretColumn = 5;

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Equal("let a = 1;", vm.SelectedDocument!.Text);
        Assert.Contains("is a keyword", vm.Status);
    }

    [AvaloniaFact]
    public async Task Cancelling_rename_changes_nothing()
    {
        FakeDialogs dialogs = new() { PromptAnswer = null };
        MainWindowViewModel vm = CreateWithScript("let a = 1;", dialogs);
        vm.CaretLine = 1;
        vm.CaretColumn = 5;

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Equal("let a = 1;", vm.SelectedDocument!.Text);
        Assert.Equal(1, dialogs.Prompts);
    }

    [AvaloniaFact]
    public async Task Rename_off_a_name_does_not_prompt()
    {
        FakeDialogs dialogs = new() { PromptAnswer = "x" };
        MainWindowViewModel vm = CreateWithScript("print(1);", dialogs);
        vm.CaretLine = 1;
        vm.CaretColumn = 7;

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Equal(0, dialogs.Prompts);
        Assert.Equal("Put the caret on a name to rename it", vm.Status);
    }

    [AvaloniaFact]
    public void Signature_help_comes_from_the_current_text()
    {
        MainWindowViewModel vm = CreateWithScript("fun area(w, h) {}\narea(1, ");

        Smolt.Tooling.SignatureHelp? help = vm.GetSignatureHelp(2, 9);

        Assert.Equal("area(w, h)", help?.Signatures[0].Label);
        Assert.Equal(1, help?.ActiveParameter);
    }

    [AvaloniaFact]
    public async Task Modules_and_completion_keep_working_while_a_function_is_typed()
    {
        const string typed =
            "fun area(w, h) {\n  let a = w * h;\n  return a;\n}\nprint(area(2, 3));";
        MainWindowViewModel vm = CreateWithScript("fun helper() {}\n");
        AvaloniaEdit.Document.TextDocument document = vm.SelectedDocument!.Document;

        foreach (char c in typed)
        {
            document.Insert(document.TextLength, c.ToString());
            await vm.AnalyzeAsync();

            Assert.Contains(vm.ScriptEntries, e => e.Name == "helper");
            Assert.True(
                vm.Problems.Count <= 2,
                $"{vm.Problems.Count} problems after typing:\n{document.Text}"
            );
        }

        Assert.Empty(vm.Problems);
    }
}
