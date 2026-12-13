using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using AvaloniaEdit;
using SmoltEditor.ViewModels;
using SmoltEditor.Views;

namespace SmoltEditor.Tests;

/// <summary>Breakpoints, pausing and stepping in the editor.</summary>
public sealed class DebuggerEditorTests : IDisposable
{
    private const string Script =
        "fun double(n) {\n  let twice = n * 2;\n  return twice;\n}\nlet a = 1;\nlet b = double(a);\nprint(b);";

    private readonly string folder = Path.Combine(
        Path.GetTempPath(),
        $"smolt-debug-{Guid.NewGuid():N}"
    );

    public DebuggerEditorTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static MainWindowViewModel Create(string source)
    {
        MainWindowViewModel vm = new(new FakeDialogs(), openWelcome: false);
        vm.SelectedDocument!.Document.Text = source;
        return vm;
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (int i = 0; i < 500 && !condition(); i++)
            await Task.Delay(10);
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition());
    }

    private static string[] ProgramOutput(MainWindowViewModel vm) =>
        vm.Output.Where(l => l.Kind == OutputKind.Program).Select(l => l.Text).ToArray();

    [AvaloniaFact]
    public async Task A_breakpoint_pauses_the_run_and_shows_where()
    {
        MainWindowViewModel vm = Create(Script);
        vm.SelectedDocument!.ToggleBreakpoint(2);

        Task run = vm.RunCommand.ExecuteAsync(null);
        await WaitUntil(() => vm.IsPaused);

        Assert.Equal(2, vm.DebugLine);
        Assert.Equal(["double", "script"], vm.CallStack.Select(f => f.Name));
        Assert.Equal("untitled-1.smolt line 6", vm.CallStack[1].Location);
        Assert.Equal(MainWindowViewModel.CallStackPanel, vm.SelectedPanel);
        Assert.Contains(vm.Variables, v => v is { Name: "n", Value: "1" });
        Assert.Contains(vm.Variables, v =>
            v.Name == "Globals" && v.Children.Any(g => g.Name == "a")
        );
        Assert.Equal("Paused at the breakpoint on line 2", vm.Status);
        Assert.Empty(ProgramOutput(vm));

        vm.ContinueCommand.Execute(null);
        await run;

        Assert.False(vm.IsPaused);
        Assert.Null(vm.DebugLine);
        Assert.Empty(vm.CallStack);
        Assert.Equal(["2"], ProgramOutput(vm));
        Assert.Contains(vm.Variables, v => v is { Name: "b", Value: "2" });
    }

    [AvaloniaFact]
    public async Task Stepping_moves_through_the_lines()
    {
        MainWindowViewModel vm = Create(Script);
        vm.SelectedDocument!.ToggleBreakpoint(6);

        Task run = vm.RunCommand.ExecuteAsync(null);
        await WaitUntil(() => vm.IsPaused);
        Assert.Equal(6, vm.DebugLine);

        vm.StepIntoCommand.Execute(null);
        await WaitUntil(() => vm.IsPaused && vm.DebugLine == 2);

        vm.StepOutCommand.Execute(null);
        await WaitUntil(() => vm.IsPaused && vm.DebugLine == 7);
        Assert.Contains(vm.Variables, v => v is { Name: "b", Value: "2" });

        vm.StepOverCommand.Execute(null);
        await run;
        Assert.Equal(["2"], ProgramOutput(vm));
    }

    [AvaloniaFact]
    public async Task Choosing_a_frame_shows_its_variables_and_line()
    {
        MainWindowViewModel vm = Create(Script);
        vm.SelectedDocument!.ToggleBreakpoint(3);

        Task run = vm.RunCommand.ExecuteAsync(null);
        await WaitUntil(() => vm.IsPaused);

        vm.SelectedFrame = vm.CallStack[1];

        Assert.Equal(6, vm.DebugLine);
        Assert.Equal("Paused in script", vm.VariablesNote);
        Assert.DoesNotContain(vm.Variables, v => v.Name == "twice");
        Assert.Contains(vm.Variables, v => v.Name == "a");

        vm.StopCommand.Execute(null);
        await run;
        Assert.False(vm.IsPaused);
        Assert.StartsWith("Stopped after", vm.Status);
    }

    [AvaloniaFact]
    public async Task A_breakpoint_set_during_a_run_takes_effect()
    {
        MainWindowViewModel vm = Create(
            "let line = input(\"? \");\nprint(line);\nprint(\"done\");"
        );

        Task run = vm.RunCommand.ExecuteAsync(null);
        await WaitUntil(() => vm.IsWaitingForInput);

        vm.SelectedDocument!.ToggleBreakpoint(3);
        vm.InputText = "hello";
        vm.SubmitInputCommand.Execute(null);
        await WaitUntil(() => vm.IsPaused);

        Assert.Equal(3, vm.DebugLine);
        Assert.Contains("hello", ProgramOutput(vm));

        vm.RunOrContinueCommand.Execute(null);
        await run;
        Assert.Contains("done", ProgramOutput(vm));
    }

    [AvaloniaFact]
    public async Task Pause_stops_a_long_run_where_it_is()
    {
        MainWindowViewModel vm = Create("let i = 0;\nwhile (true) {\n  i = i + 1;\n}");

        Task run = vm.RunCommand.ExecuteAsync(null);
        // Let it get into the loop first.
        await Task.Delay(200);
        vm.PauseCommand.Execute(null);
        await WaitUntil(() => vm.IsPaused);

        Assert.Contains(vm.DebugLine, new int?[] { 2, 3 });
        Assert.StartsWith("Paused on line", vm.Status);

        vm.StopCommand.Execute(null);
        await run;
        Assert.False(vm.IsRunning);
    }

    [AvaloniaFact]
    public async Task Pausing_in_an_imported_file_opens_it()
    {
        string maths = Path.Combine(folder, "maths.smolt");
        File.WriteAllText(maths, "fun half(n) {\n  return n / 2;\n}");
        string main = Path.Combine(folder, "main.smolt");
        File.WriteAllText(main, "import \"maths.smolt\" as maths;\nprint(maths.half(10));");

        MainWindowViewModel vm = new(new FakeDialogs(), openWelcome: false);
        await vm.OpenFileAsync(maths);
        vm.SelectedDocument!.ToggleBreakpoint(2);
        await vm.OpenFileAsync(main);

        Task run = vm.RunCommand.ExecuteAsync(null);
        await WaitUntil(() => vm.IsPaused);

        Assert.Equal("maths.smolt", vm.SelectedDocument!.FileName);
        Assert.Equal(2, vm.DebugLine);
        Assert.Equal(["half", "script"], vm.CallStack.Select(f => f.Name));
        Assert.Equal("maths.smolt line 2", vm.CallStack[0].Location);
        Assert.Equal("Paused at the breakpoint on line 2 of maths.smolt", vm.Status);

        vm.ContinueCommand.Execute(null);
        await run;
        Assert.Equal(["5"], ProgramOutput(vm));
    }

    [AvaloniaFact]
    public void Breakpoints_follow_their_line_as_the_text_changes()
    {
        MainWindowViewModel vm = Create("print(1);\nprint(2);\nprint(3);");
        DocumentViewModel document = vm.SelectedDocument!;
        document.ToggleBreakpoint(2);

        document.Document.Insert(0, "print(0);\n");

        Assert.Equal([3], document.BreakpointLines);
        document.ToggleBreakpoint(3);
        Assert.Empty(document.BreakpointLines);
    }

    [AvaloniaFact]
    public async Task F9_sets_a_breakpoint_and_the_window_shows_the_pause()
    {
        MainWindow window = new();
        window.Show();
        MainWindowViewModel vm = window.ViewModel;
        vm.SelectedDocument!.Document.Text = Script;
        TextEditor editor = window.FindControl<TextEditor>("Editor")!;
        editor.TextArea.Caret.Line = 2;
        Dispatcher.UIThread.RunJobs();

        window.KeyPressQwerty(PhysicalKey.F9, RawInputModifiers.None);
        Assert.Equal([2], vm.SelectedDocument.BreakpointLines);

        Task run = vm.RunCommand.ExecuteAsync(null);
        await WaitUntil(() => vm.IsPaused);

        ListBox stack = window.FindControl<ListBox>("CallStackList")!;
        Assert.True(stack.IsEffectivelyVisible);
        window.SaveScreenshotForReview("debugger.png");

        window.KeyPressQwerty(PhysicalKey.F10, RawInputModifiers.None);
        await WaitUntil(() => vm.IsPaused && vm.DebugLine == 3);

        window.KeyPressQwerty(PhysicalKey.F5, RawInputModifiers.None);
        await run;
        window.Close();
    }
}
