using Smolt.Ast;
using Smolt.Runtime;

namespace Smolt.Tests;

/// <summary>
/// Scripts run as closures compiled once (<see cref="ClosureCompiler"/>), or with SMOLT_CLOSURES=0
/// by visiting each node, as CI also runs every test. These check which is in effect and the
/// places where the two could part: errors' places, limits, the debugger and the REPL.
/// </summary>
public class ClosureCompilerTests
{
    private const string Loop = """
        fun count(n) {
            let total = 0
            for (let i = 0; i < n; i++) {
                total += i * 2
            }
            return total
        }
        print(count(10))
        """;

    [Fact]
    public void A_script_is_compiled_unless_turned_off()
    {
        SmoltScript script = SmoltLang.Compile(Loop);
        FunctionStmt count = Assert.IsType<FunctionStmt>(script.Statements[0]);
        Assert.Equal(ClosureCompiler.Enabled, count.Body[0].Compiled != null);
        Assert.Equal(
            System.Environment.GetEnvironmentVariable("SMOLT_CLOSURES") != "0",
            ClosureCompiler.Enabled
        );
    }

    [Fact]
    public void Analysis_for_the_editor_compiles_nothing()
    {
        AnalysisResult analysis = SmoltLang.Analyze(Loop);
        FunctionStmt count = Assert.IsType<FunctionStmt>(analysis.Statements[0]);
        Assert.Null(count.Body[0].Compiled);
    }

    [Fact]
    public void An_error_in_compiled_code_has_its_place_and_stack_trace()
    {
        SmoltRunner runner = new();
        RunResult result = runner.Run(
            """
            fun f(x) {
                let y = x * 2
                return y + nil
            }
            f(1)
            """
        );
        Assert.True(result.HasRuntimeError);
        Diagnostic error = Assert.Single(runner.Smolt.Diagnostics);
        Assert.Equal(3, error.Line);
        Assert.Equal(["f", "script"], error.StackTrace.Select(f => f.Function));
    }

    [Fact]
    public void A_step_limit_stops_a_compiled_loop_at_its_keyword()
    {
        SmoltRunner runner = new();
        runner.Smolt.MaxSteps = 1000;
        RunResult result = runner.Run("let n = 0\n\nwhile (true) {\n    n++\n}");
        Assert.True(result.HasRuntimeError);
        Diagnostic error = Assert.Single(runner.Smolt.Diagnostics);
        Assert.Contains("more than 1,000 steps", error.Message);
        Assert.Equal(3, error.Line);
    }

    [Fact]
    public void The_debugger_pauses_in_code_that_would_be_compiled()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        List<int> lines = [];
        smolt.Debugger = new Debugger(pause =>
        {
            lines.Add(pause.Line);
            return DebugAction.StepInto;
        });
        smolt.Debugger.RequestPause();
        smolt.Run("let a = 1\nfor (let i = 0; i < 2; i++) {\n    a = a + i\n}");
        Assert.Equal([1, 2, 3, 3], lines);
    }

    [Fact]
    public void The_repl_shows_a_top_level_value_and_not_one_in_a_loop()
    {
        StringWriter output = new();
        SmoltLang smolt = new(output, new StringWriter()) { ShowExpressionValues = true };
        smolt.Run("1 + 2");
        smolt.Run("for (let i = 0; i < 2; i++) { i * 10 }");
        Assert.Equal("3", output.ToString().Trim());
    }
}
