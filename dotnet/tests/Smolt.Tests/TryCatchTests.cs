namespace Smolt.Tests;

public class TryCatchTests
{
    [Fact]
    public void A_thrown_value_reaches_the_catch_block_as_it_was()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            try { throw ["bad", 42]; print("not reached"); }
            catch (e) { print(e[1]); }
            print("after");
            """
        );

        Assert.Equal(["42", "after"], result.Output);
        Assert.False(result.HasError, result.Errors);
    }

    [Fact]
    public void Runtime_errors_are_caught_as_their_message()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            try { let xs = [1]; print(xs[5]); } catch (e) { print("caught: " + e); }
            """
        );

        Assert.Equal(["caught: List index 5 is out of range (count 1)."], result.Output);
    }

    [Fact]
    public void Errors_unwind_through_function_calls_and_loops()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun check(n) { if (n > 2) throw "too big: " + n; return n; }
            fun total(xs) { let t = 0; for (let x in xs) t += check(x); return t; }
            try { print(total([1, 2, 3])); } catch (e) { print(e); }
            print(total([1, 1]));
            """
        );

        Assert.Equal(["too big: 3", "2"], result.Output);
    }

    [Fact]
    public void Catch_without_a_name_and_nested_try()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            try {
                try { throw 1; } catch (e) { throw e + 1; }
            } catch { print("outer"); }
            try { throw 5; } catch (e) { try { throw e * 2; } catch (inner) { print(inner); } }
            """
        );

        Assert.Equal(["outer", "10"], result.Output);
        Assert.False(result.HasError, result.Errors);
    }

    [Fact]
    public void An_uncaught_throw_is_a_runtime_error_at_the_throw()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            print("start");
            throw "it broke";
            """
        );

        Assert.Equal(["start"], result.Output);
        Assert.True(result.HasRuntimeError);
        Assert.Contains("it broke", result.Errors);
        Assert.Contains("line 2", result.Errors);
    }

    [Fact]
    public void Return_break_and_continue_pass_through_try()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun f() { try { return 1; } catch { return 2; } }
            print(f());
            for (let i in range(5)) { try { if (i == 1) continue; if (i == 3) break; print(i); } catch {} }
            """
        );

        Assert.Equal(["1", "0", "2"], result.Output);
    }

    [Fact]
    public void A_stopped_script_is_not_caught()
    {
        using CancellationTokenSource stop = new();
        stop.Cancel();
        RunResult result = new SmoltRunner().Run(
            """
            try { while (true) {} } catch { print("caught"); }
            """,
            stop.Token
        );

        Assert.Empty(result.Output);
        Assert.True(result.HasRuntimeError);
    }

    [Fact]
    public void Try_needs_a_catch()
    {
        RunResult result = SmoltRunner.RunOnce("try { print(1); }");

        Assert.True(result.HasError);
        Assert.Contains("Expect 'catch' or 'finally'", result.Errors);
    }
}
