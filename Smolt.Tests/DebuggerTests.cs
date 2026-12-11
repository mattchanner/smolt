using Smolt.Runtime;

namespace Smolt.Tests;

/// <summary>Breakpoints, stepping and what a paused script shows.</summary>
public class DebuggerTests
{
    private const string Script = """
        let total = 0;
        fun add(n) {
          let doubled = n * 2;
          total += doubled;
          return doubled;
        }
        for (let i in [1, 2]) {
          add(i);
        }
        print total;
        """;

    /// <summary>Runs a script, pausing where the debugger says, answering each pause from the list.</summary>
    private static (List<PauseInfo> Pauses, RunResult Result) Debug(string source, int[] breakpoints, params DebugAction[] actions)
    {
        List<PauseInfo> pauses = [];
        Queue<DebugAction> answers = new(actions);
        Debugger debugger = new(pause =>
        {
            pauses.Add(pause);
            return answers.Count > 0 ? answers.Dequeue() : DebugAction.Continue;
        });
        debugger.SetBreakpoints(null, breakpoints);

        SmoltRunner runner = new();
        runner.Smolt.Debugger = debugger;
        return (pauses, runner.Run(source));
    }

    private static int[] Lines(List<PauseInfo> pauses) => pauses.Select(p => p.Line).ToArray();

    [Fact]
    public void A_breakpoint_pauses_each_time_its_line_runs()
    {
        var (pauses, result) = Debug(Script, [4]);

        Assert.Equal([4, 4], Lines(pauses));
        Assert.All(pauses, p => Assert.Equal("Breakpoint", p.Reason));
        Assert.Equal(["6"], result.Output);
    }

    [Fact]
    public void A_paused_script_shows_its_call_stack_and_variables()
    {
        var (pauses, _) = Debug(Script, [4]);
        PauseInfo first = pauses[0];

        Assert.Equal(["add", "script"], first.Frames.Select(f => f.Name));
        Assert.Equal([4, 8], first.Frames.Select(f => f.Line));
        Assert.Equal(["n = 1", "doubled = 2"], first.Frames[0].Locals.Select(v => $"{v.Name} = {v.Value}"));
        Assert.Equal(["total = 0"], first.Globals.Select(v => $"{v.Name} = {v.Value}"));
        Assert.Equal(["i = 1"], first.Frames[1].Locals.Select(v => $"{v.Name} = {v.Value}"));
    }

    [Fact]
    public void Step_over_runs_calls_and_stays_in_the_function()
    {
        var (pauses, _) = Debug(Script, [7], DebugAction.StepOver, DebugAction.StepOver, DebugAction.StepOver, DebugAction.Continue);

        Assert.Equal([7, 8, 8, 10], Lines(pauses));
    }

    [Fact]
    public void Step_into_goes_into_calls_and_step_out_returns()
    {
        var (pauses, _) = Debug(Script, [8], DebugAction.StepInto, DebugAction.StepInto, DebugAction.StepOut, DebugAction.Stop);

        Assert.Equal([8, 3, 4, 8], Lines(pauses));
        Assert.Equal(["add", "script"], pauses[1].Frames.Select(f => f.Name));
        Assert.Equal(["script"], pauses[3].Frames.Select(f => f.Name));
    }

    [Fact]
    public void A_statement_inside_another_on_the_same_line_does_not_pause_again()
    {
        var (pauses, _) = Debug("""
            let n = 0;
            if (n == 0) print "zero";
            print "done";
            """, [2], DebugAction.StepOver, DebugAction.Continue);

        Assert.Equal([2, 3], Lines(pauses));
    }

    [Fact]
    public void Stop_ends_the_run()
    {
        var (pauses, result) = Debug(Script, [4], DebugAction.Stop);

        Assert.Single(pauses);
        Assert.Empty(result.Output);
        Assert.Contains("Execution cancelled.", result.Errors);
    }

    [Fact]
    public void A_pause_request_stops_at_the_next_statement()
    {
        Debugger? debugger = null;
        List<PauseInfo> pauses = [];
        debugger = new Debugger(pause =>
        {
            pauses.Add(pause);
            return DebugAction.Continue;
        });

        SmoltRunner runner = new();
        runner.Smolt.Debugger = debugger;
        debugger.RequestPause();
        runner.Run("print 1;\nprint 2;");

        Assert.Equal([1], Lines(pauses));
        Assert.Equal("Paused", pauses[0].Reason);
    }

    [Fact]
    public void Methods_show_self_and_lambdas_their_parameters()
    {
        var (pauses, _) = Debug("""
            class Box {
              init(size) {
                self.size = size;
              }
            }
            let twice = (x) =>
              x * 2;
            Box(3);
            twice(4);
            """, [3, 7]);

        Assert.Equal("3 7", string.Join(" ", Lines(pauses)));
        Assert.Equal(["init", "script"], pauses[0].Frames.Select(f => f.Name));
        Assert.Equal(["size = 3", "self = Box instance"], pauses[0].Frames[0].Locals.Select(v => $"{v.Name} = {v.Value}"));
        Assert.Equal(["<lambda>", "script"], pauses[1].Frames.Select(f => f.Name));
        Assert.Equal(["x = 4"], pauses[1].Frames[0].Locals.Select(v => $"{v.Name} = {v.Value}"));
    }

    [Fact]
    public void A_breakpoint_stops_on_its_own_line_when_a_statement_starts_there()
    {
        AnalysisResult analysis = SmoltLang.Analyze(Script);

        Assert.Equal(1, analysis.BreakpointLine(1));
        Assert.Equal(3, analysis.BreakpointLine(3));
        Assert.Equal(8, analysis.BreakpointLine(8));
    }

    [Fact]
    public void A_breakpoint_where_no_statement_starts_moves_to_the_next_line_that_has_one()
    {
        AnalysisResult analysis = SmoltLang.Analyze("""
            let a = 1;

            // a comment
            let b = [
              1,
              2
            ];
            if (a) {
              print b;
            }
            """);

        Assert.Equal(4, analysis.BreakpointLine(2));
        Assert.Equal(4, analysis.BreakpointLine(3));
        Assert.Equal(8, analysis.BreakpointLine(5));
        Assert.Null(analysis.BreakpointLine(10));
        Assert.Null(analysis.BreakpointLine(40));
    }

    [Fact]
    public void The_lines_a_breakpoint_stops_on_are_the_lines_stepping_visits()
    {
        var (pauses, _) = Debug(Script, [1], Enumerable.Repeat(DebugAction.StepInto, 100).ToArray());

        Assert.Equal(Lines(pauses).Distinct().Order(), SmoltLang.Analyze(Script).StatementLines);
    }

    [Fact]
    public void A_lambda_with_an_arrow_body_stops_on_its_body_line()
    {
        AnalysisResult analysis = SmoltLang.Analyze("let twice = (x) =>\n  x * 2;\n");

        Assert.Equal([1, 2], analysis.StatementLines);
    }

    [Fact]
    public void Without_a_debugger_nothing_pauses()
    {
        RunResult result = SmoltRunner.RunOnce(Script);

        Assert.Equal(["6"], result.Output);
    }
}
