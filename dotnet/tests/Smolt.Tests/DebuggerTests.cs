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
        print(total);
        """;

    /// <summary>Runs a script, pausing where the debugger says, answering each pause from the list.</summary>
    private static (List<PauseInfo> Pauses, RunResult Result) Debug(
        string source,
        int[] breakpoints,
        params DebugAction[] actions
    ) => Debug(source, breakpoints, PauseOnErrors.Never, actions);

    private static (List<PauseInfo> Pauses, RunResult Result) Debug(
        string source,
        int[] breakpoints,
        PauseOnErrors onErrors,
        params DebugAction[] actions
    )
    {
        List<PauseInfo> pauses = [];
        Queue<DebugAction> answers = new(actions);
        Debugger debugger = new(pause =>
        {
            pauses.Add(pause);
            return answers.Count > 0 ? answers.Dequeue() : DebugAction.Continue;
        });
        debugger.SetBreakpoints(null, breakpoints);
        debugger.PauseOnErrors = onErrors;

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
        Assert.Equal(
            ["n = 1", "doubled = 2"],
            first.Frames[0].Locals.Select(v => $"{v.Name} = {v.Value}")
        );
        Assert.Equal(["total = 0"], first.Globals.Select(v => $"{v.Name} = {v.Value}"));
        Assert.Equal(["i = 1"], first.Frames[1].Locals.Select(v => $"{v.Name} = {v.Value}"));
    }

    [Fact]
    public void Step_over_runs_calls_and_stays_in_the_function()
    {
        var (pauses, _) = Debug(
            Script,
            [7],
            DebugAction.StepOver,
            DebugAction.StepOver,
            DebugAction.StepOver,
            DebugAction.Continue
        );

        Assert.Equal([7, 8, 8, 10], Lines(pauses));
    }

    [Fact]
    public void Step_into_goes_into_calls_and_step_out_returns()
    {
        var (pauses, _) = Debug(
            Script,
            [8],
            DebugAction.StepInto,
            DebugAction.StepInto,
            DebugAction.StepOut,
            DebugAction.Stop
        );

        Assert.Equal([8, 3, 4, 8], Lines(pauses));
        Assert.Equal(["add", "script"], pauses[1].Frames.Select(f => f.Name));
        Assert.Equal(["script"], pauses[3].Frames.Select(f => f.Name));
    }

    [Fact]
    public void A_statement_inside_another_on_the_same_line_does_not_pause_again()
    {
        var (pauses, _) = Debug(
            """
            let n = 0;
            if (n == 0) print("zero");
            print("done");
            """,
            [2],
            DebugAction.StepOver,
            DebugAction.Continue
        );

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
        runner.Run("print(1);\nprint(2);");

        Assert.Equal([1], Lines(pauses));
        Assert.Equal("Paused", pauses[0].Reason);
    }

    [Fact]
    public void Methods_show_self_and_lambdas_their_parameters()
    {
        var (pauses, _) = Debug(
            """
            class Box {
              init(size) {
                self.size = size;
              }
            }
            let twice = (x) =>
              x * 2;
            Box(3);
            twice(4);
            """,
            [3, 7]
        );

        Assert.Equal("3 7", string.Join(" ", Lines(pauses)));
        Assert.Equal(["init", "script"], pauses[0].Frames.Select(f => f.Name));
        Assert.Equal(
            ["size = 3", "self = Box instance"],
            pauses[0].Frames[0].Locals.Select(v => $"{v.Name} = {v.Value}")
        );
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
        AnalysisResult analysis = SmoltLang.Analyze(
            """
            let a = 1;

            // a comment
            let b = [
              1,
              2
            ];
            if (a) {
              print(b);
            }
            """
        );

        Assert.Equal(4, analysis.BreakpointLine(2));
        Assert.Equal(4, analysis.BreakpointLine(3));
        Assert.Equal(8, analysis.BreakpointLine(5));
        Assert.Null(analysis.BreakpointLine(10));
        Assert.Null(analysis.BreakpointLine(40));
    }

    [Fact]
    public void The_lines_a_breakpoint_stops_on_are_the_lines_stepping_visits()
    {
        var (pauses, _) = Debug(
            Script,
            [1],
            Enumerable.Repeat(DebugAction.StepInto, 100).ToArray()
        );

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

    // ---- Pausing on errors ----

    private const string Failing = """
        fun check(n) {
          let limit = 2;
          if (n > limit) throw "too big: ${n}";
          return n;
        }
        try {
          check(5);
        } catch (e) {
          print(e);
        }
        let total = 1 + nil;
        print("never");
        """;

    [Fact]
    public void An_uncaught_error_pauses_where_it_happened_with_its_variables()
    {
        var (pauses, result) = Debug(Failing, [], PauseOnErrors.Uncaught);

        PauseInfo pause = Assert.Single(pauses);
        Assert.Equal("Error", pause.Reason);
        Assert.Equal(11, pause.Line);
        Assert.Equal(["too big: 5"], result.Output);
        Assert.StartsWith(pause.Error!, result.Errors);
    }

    [Fact]
    public void All_errors_pause_where_they_are_thrown_even_when_caught()
    {
        var (pauses, _) = Debug(Failing, [], PauseOnErrors.All);

        Assert.Equal([3, 11], Lines(pauses));
        Assert.Equal("too big: 5", pauses[0].Error);
        Assert.Equal(["check", "script"], pauses[0].Frames.Select(f => f.Name));
        Assert.Equal(
            ["n = 5", "limit = 2"],
            pauses[0].Frames[0].Locals.Select(v => $"{v.Name} = {v.Value}")
        );
    }

    [Fact]
    public void An_error_pauses_once_however_many_calls_it_leaves()
    {
        var (pauses, _) = Debug(
            """
            fun inner() { return 1 + nil; }
            fun outer() { return inner(); }
            outer();
            """,
            [],
            PauseOnErrors.Uncaught
        );

        Assert.Equal([1], Lines(pauses));
    }

    [Fact]
    public void Errors_dont_pause_unless_asked()
    {
        var (pauses, _) = Debug(Failing, []);

        Assert.Empty(pauses);
    }

    [Fact]
    public void Stopping_at_an_error_pause_isnt_caught_by_the_script()
    {
        var (pauses, result) = Debug(
            """
            try {
              let x = 1 + nil;
            } catch (e) {
              print("caught");
            }
            print("after");
            """,
            [],
            PauseOnErrors.All,
            DebugAction.Stop
        );

        Assert.Single(pauses);
        Assert.Empty(result.Output);
    }

    [Fact]
    public void Stopping_at_a_breakpoint_isnt_caught_by_the_script()
    {
        var (_, result) = Debug(
            """
            try {
              print("inside");
            } catch (e) {
              print("caught");
            }
            print("after");
            """,
            [2],
            DebugAction.Stop
        );

        Assert.Empty(result.Output);
    }
}
