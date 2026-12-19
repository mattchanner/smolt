using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using SmoltEditor.ViewModels;
using SmoltEditor.Views;

namespace SmoltEditor.Tests;

/// <summary>The REPL tab: entries run in one interpreter that keeps what they define.</summary>
public class ReplPanelTests
{
    private static MainWindowViewModel Create() => new(new FakeDialogs(), openWelcome: false);

    private static async Task Enter(MainWindowViewModel vm, string entry)
    {
        vm.ReplText = entry;
        await vm.SubmitReplCommand.ExecuteAsync(null);
    }

    private static string[] Lines(MainWindowViewModel vm, OutputKind kind) =>
        vm.ReplLines.Where(l => l.Kind == kind).Select(l => l.Text).ToArray();

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (int i = 0; i < 500 && !condition(); i++)
            await Task.Delay(10);

        Assert.True(condition());
    }

    [AvaloniaFact]
    public async Task Entries_share_their_globals_and_an_expression_shows_its_value()
    {
        MainWindowViewModel vm = Create();

        await Enter(vm, "let x = 2");
        await Enter(vm, "fun triple(n) {\n    return n * 3;\n}");
        await Enter(vm, "triple(x)");

        Assert.Equal(
            ["> let x = 2", "> fun triple(n) {", "...     return n * 3;", "... }", "> triple(x)"],
            Lines(vm, OutputKind.Entry)
        );
        Assert.Equal(["6"], Lines(vm, OutputKind.Program));
        Assert.Equal("", vm.ReplText);
    }

    [AvaloniaFact]
    public async Task Entries_may_send_requests_as_the_command_line_does()
    {
        MainWindowViewModel vm = Create();

        // Nothing listens there; what matters is that the request was tried, not refused.
        await Enter(
            vm,
            "try {\n    Http.delete(\"http://127.0.0.1:9/\", { timeout: 0.5 })\n} catch (e) {\n    print(e.kind)\n}"
        );

        Assert.Equal(["module"], Lines(vm, OutputKind.Program));
    }

    [AvaloniaFact]
    public async Task An_error_is_shown_and_the_session_carries_on()
    {
        MainWindowViewModel vm = Create();

        await Enter(vm, "let x = 1");
        await Enter(vm, "nope()");
        await Enter(vm, "x + 1");

        Assert.Contains(Lines(vm, OutputKind.Error), l => l.Contains("nope"));
        Assert.Equal(["2"], Lines(vm, OutputKind.Program));
    }

    [AvaloniaFact]
    public void Enter_runs_a_whole_entry_and_waits_for_the_rest_of_one_left_open()
    {
        MainWindowViewModel vm = Create();

        Assert.True(vm.ReplEntryIsReady("1 + 2"));
        Assert.False(vm.ReplEntryIsReady("fun f() {"));
        Assert.False(vm.ReplEntryIsReady("1 +"));
        Assert.False(vm.ReplEntryIsReady("   "));
        // A blank line runs it anyway, as in the command-line REPL.
        Assert.True(vm.ReplEntryIsReady("fun f() {\n"));
    }

    [AvaloniaFact]
    public async Task Up_and_down_step_through_earlier_entries()
    {
        MainWindowViewModel vm = Create();
        await Enter(vm, "1");
        await Enter(vm, "2");

        Assert.True(vm.StepReplHistory(-1));
        Assert.Equal("2", vm.ReplText);
        Assert.True(vm.StepReplHistory(-1));
        Assert.Equal("1", vm.ReplText);
        Assert.False(vm.StepReplHistory(-1));
        Assert.True(vm.StepReplHistory(1));
        Assert.True(vm.StepReplHistory(1));
        Assert.Equal("", vm.ReplText);
        Assert.False(vm.StepReplHistory(1));
    }

    [AvaloniaFact]
    public async Task Reset_forgets_what_was_defined()
    {
        MainWindowViewModel vm = Create();
        await Enter(vm, "let x = 1");

        vm.ResetReplCommand.Execute(null);
        await Enter(vm, "x");

        Assert.Contains(Lines(vm, OutputKind.Error), l => l.Contains("Undefined variable 'x'"));
    }

    [AvaloniaFact]
    public async Task Input_takes_the_next_line_typed()
    {
        MainWindowViewModel vm = Create();

        vm.ReplText = "let name = input(\"Name? \")";
        Task entry = vm.SubmitReplCommand.ExecuteAsync(null);
        await WaitUntil(() => vm.IsReplWaitingForInput);
        Assert.Equal("Name? ", vm.ReplLines[^1].Text);

        await Enter(vm, "Ada");
        await entry;
        await Enter(vm, "name");

        Assert.Equal("\"Ada\"", vm.ReplLines[^1].Text);
    }

    [AvaloniaFact]
    public async Task Stop_ends_an_entry_that_runs_forever()
    {
        MainWindowViewModel vm = Create();

        vm.ReplText = "while (true) {}";
        Task entry = vm.SubmitReplCommand.ExecuteAsync(null);
        await WaitUntil(() => vm.IsReplRunning);

        vm.StopReplCommand.Execute(null);
        await entry;

        Assert.False(vm.IsReplRunning);
        Assert.Equal("Stopped", vm.ReplLines[^1].Text);
    }

    [AvaloniaFact]
    public async Task Typing_an_entry_and_pressing_enter_runs_it()
    {
        MainWindow window = new();
        window.Show();
        window.ViewModel.ShowReplCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        TextBox box = window.FindControl<TextBox>("ReplBox")!;
        Assert.True(box.IsFocused);

        box.Text = "help(Math.abs)";
        box.CaretIndex = box.Text.Length;
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await WaitUntil(() =>
            !window.ViewModel.IsReplRunning && window.ViewModel.ReplLines.Count > 1
        );
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("> help(Math.abs)", window.ViewModel.ReplLines[0].Text);
        Assert.Equal("Math.abs(x)", window.ViewModel.ReplLines[1].Text);
        Assert.Equal("", box.Text);
        window.SaveScreenshotForReview("repl.png");
        window.Close();
    }

    [AvaloniaFact]
    public void Enter_in_an_entry_left_open_starts_a_new_line()
    {
        MainWindow window = new();
        window.Show();
        window.ViewModel.ShowReplCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        TextBox box = window.FindControl<TextBox>("ReplBox")!;
        box.Text = "fun f() {";
        box.CaretIndex = box.Text.Length;
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(window.ViewModel.ReplLines);
        Assert.Contains('\n', box.Text!.Replace("\r\n", "\n"));
        window.Close();
    }
}
