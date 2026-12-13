using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Smolt;
using SmoltEditor.ViewModels;
using SmoltEditor.Views;

namespace SmoltEditor.Tests;

/// <summary>Hovering a variable while paused shows its value.</summary>
public sealed class DebugHoverTests
{
    private const string Script = """
        let count = 3
        class Box {
          init(size) { self.size = size }
        }
        fun pack(n) {
          let box = Box(n)
          return box
        }
        fun unused(m) {
          return m
        }
        let packed = pack(count)
        print(packed.size)
        """;

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (int i = 0; i < 500 && !condition(); i++)
            await Task.Delay(10);
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition());
    }

    private static async Task<(MainWindow Window, MainWindowViewModel Vm, Task Run)> PausedAt(int line)
    {
        MainWindow window = new();
        window.Show();
        MainWindowViewModel vm = window.ViewModel;
        vm.SelectedDocument!.Document.Text = Script.Replace("\r\n", "\n");
        vm.SelectedDocument.ToggleBreakpoint(line);
        Task run = vm.RunCommand.ExecuteAsync(null);
        await WaitUntil(() => vm.IsPaused);
        return (window, vm, run);
    }

    private static async Task Finish(MainWindowViewModel vm, Task run)
    {
        vm.StopCommand.Execute(null);
        await run;
    }

    [AvaloniaFact]
    public async Task Locals_globals_and_fields_show_their_values_in_the_paused_function()
    {
        var (_, vm, run) = await PausedAt(7);

        Assert.Equal("3", vm.DebugValueAt(5, 10)?.Value);           // n
        VariableNode box = vm.DebugValueAt(7, 11)!;                 // box
        Assert.Equal("box", box.Name);
        Assert.Contains(box.Children, c => c is { Name: "size", Value: "3" });
        Assert.Equal("3", vm.DebugValueAt(1, 6)?.Value);            // count

        await Finish(vm, run);
    }

    [AvaloniaFact]
    public async Task Code_not_running_in_the_frame_shows_no_value()
    {
        var (_, vm, run) = await PausedAt(7);

        Assert.Null(vm.DebugValueAt(10, 10));                       // m, in a function not called
        Assert.Null(vm.DebugValueAt(5, 6));                         // pack, a function

        await Finish(vm, run);
        Assert.Null(vm.DebugValueAt(1, 6));                         // not paused
    }

    [AvaloniaFact]
    public async Task A_field_path_and_the_outer_frame_are_followed()
    {
        var (_, vm, run) = await PausedAt(13);

        Assert.Equal("packed.size", vm.DebugValueAt(13, 15)?.Name);
        Assert.Equal("3", vm.DebugValueAt(13, 15)?.Value);
        Assert.Null(vm.DebugValueAt(7, 11));                        // box, its function has returned

        await Finish(vm, run);
    }

    [AvaloniaFact]
    public async Task Hovering_a_variable_while_paused_shows_its_value_not_its_declaration()
    {
        var (window, vm, run) = await PausedAt(7);

        StackPanel content = Assert.IsType<StackPanel>(window.HoverContentAt(7, 11));
        Assert.Equal("box = Box instance", ((TextBlock)content.Children[0]).Text);

        await Finish(vm, run);
        StackPanel normal = Assert.IsType<StackPanel>(window.HoverContentAt(7, 11));
        Assert.StartsWith("let box", ((TextBlock)normal.Children[0]).Text);
    }

    [AvaloniaFact]
    public void The_breakpoint_gutter_shows_a_hand()
    {
        MainWindow window = new();
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Editor.BreakpointMargin margin = window.Editor.TextArea.LeftMargins.OfType<Editor.BreakpointMargin>().Single();
        Assert.NotNull(margin.Cursor);
    }
}
