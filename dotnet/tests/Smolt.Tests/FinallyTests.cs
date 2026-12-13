namespace Smolt.Tests;

/// <summary>try ... finally: the finally block runs however the try ends.</summary>
public class FinallyTests
{
    private static RunResult Run(string source) => SmoltRunner.RunOnce(source);

    private static string[] Output(string source)
    {
        RunResult result = Run(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    [Fact]
    public void Finally_runs_after_the_try_and_after_the_catch()
    {
        Assert.Equal(
            ["try", "finally"],
            Output("try { print(\"try\") } finally { print(\"finally\") }")
        );
        Assert.Equal(
            ["catch boom", "finally"],
            Output(
                "try { throw \"boom\" } catch (e) { print(\"catch ${e}\") } finally { print(\"finally\") }"
            )
        );
    }

    [Fact]
    public void Finally_runs_on_return_and_keeps_the_value()
    {
        Assert.Equal(
            ["closing", "42"],
            Output(
                """
                fun close() { print("closing"); return "ignored"; }
                fun f() {
                  try { return 42 } finally { close() }
                }
                print(f())
                """
            )
        );
    }

    [Fact]
    public void A_return_in_finally_replaces_the_result_and_the_error()
    {
        Assert.Equal(
            ["2", "3"],
            Output(
                """
                fun f() { try { return 1 } finally { return 2 } }
                fun g() { try { throw "lost" } finally { return 3 } }
                print(f())
                print(g())
                """
            )
        );
    }

    [Fact]
    public void Finally_runs_on_break_and_continue()
    {
        Assert.Equal(
            ["0", "cleanup 0", "cleanup 1", "2", "cleanup 2"],
            Output(
                """
                for (let i = 0; i < 5; i++) {
                  try {
                    if (i == 1) continue
                    print(i)
                    if (i == 2) break
                  } finally {
                    print("cleanup ${i}")
                  }
                }
                """
            )
        );
    }

    [Fact]
    public void An_error_without_a_catch_goes_on_after_finally()
    {
        RunResult result = Run(
            """
            try { nope() } finally { print("finally") }
            print("not reached")
            """
        );

        Assert.True(result.HasError || result.HasRuntimeError);
        Assert.Equal(["finally"], result.Output);
    }

    [Fact]
    public void An_error_in_catch_still_runs_finally()
    {
        RunResult result = Run(
            """
            try {
              try { throw "first" } catch (e) { throw "second" } finally { print("inner finally") }
            } catch (e) {
              print("caught ${e}")
            }
            """
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["inner finally", "caught second"], result.Output);
    }

    [Fact]
    public void Stop_doesnt_run_finally()
    {
        using CancellationTokenSource stop = new();
        stop.Cancel();
        SmoltRunner runner = new();
        RunResult result = runner.Run(
            "try { while (true) {} } finally { print(\"finally\") }",
            stop.Token
        );

        Assert.Empty(result.Output);
    }

    [Fact]
    public void Try_needs_catch_or_finally()
    {
        RunResult result = Run("try { }");

        Assert.True(result.HasError);
        Assert.Contains("Expect 'catch' or 'finally' after the try block.", result.Errors);
    }
}
