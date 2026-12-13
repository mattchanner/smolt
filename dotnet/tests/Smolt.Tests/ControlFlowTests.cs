namespace Smolt.Tests;

public class ControlFlowTests
{
    [Fact]
    public void For_loop_variable_is_visible_in_body_inside_a_function()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun f() {
                for (let i = 0; i < 3; i++) { print(i); }
            }
            f();
            """
        );

        Assert.Equal(["0", "1", "2"], result.Output);
        Assert.False(result.HasRuntimeError, result.Errors);
    }

    [Fact]
    public void For_loop_checks_condition_before_first_iteration()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            for (let i = 0; i < 0; i++) print(i);
            print("done");
            """
        );

        Assert.Equal(["done"], result.Output);
    }

    [Fact]
    public void For_loop_variable_is_scoped_to_the_loop()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            for (let i = 0; i < 1; i++) {}
            print(i);
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Undefined variable 'i'", result.Errors);
    }

    [Fact]
    public void For_loop_condition_uses_truthiness()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let n = 2;
            for (; n; ) { print(n); n = nil; }
            """
        );

        Assert.Equal(["2"], result.Output);
        Assert.False(result.HasRuntimeError, result.Errors);
    }

    [Fact]
    public void For_loop_continue_still_runs_increment()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            for (let i = 0; i < 5; i++) {
                if (i % 2 == 0) continue;
                print(i);
            }
            """
        );

        Assert.Equal(["1", "3"], result.Output);
    }

    [Fact]
    public void For_loop_break_exits_loop()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            for (let i = 0; i < 10; i++) {
                if (i == 2) break;
                print(i);
            }
            print("after");
            """
        );

        Assert.Equal(["0", "1", "after"], result.Output);
    }

    [Fact]
    public void For_loop_without_clauses_runs_until_break()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let i = 0;
            for (;;) { i++; if (i == 3) break; }
            print(i);
            """
        );

        Assert.Equal(["3"], result.Output);
    }

    [Fact]
    public void Closures_capture_each_for_loop_body_scope()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let fns = [];
            for (let i = 0; i < 3; i++) {
                let j = i;
                fns.add(lambda () { return j; });
            }
            print(fns.at(0)());
            print(fns.at(2)());
            """
        );

        Assert.Equal(["0", "2"], result.Output);
    }

    [Fact]
    public void While_loop_break_and_continue()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let i = 0;
            while (true) {
                i++;
                if (i == 2) continue;
                if (i > 4) break;
                print(i);
            }
            """
        );

        Assert.Equal(["1", "3", "4"], result.Output);
    }

    [Fact]
    public void Break_after_a_nested_loop_is_allowed()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            while (true) {
                while (true) { break; }
                break;
            }
            print("ok");
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["ok"], result.Output);
    }

    [Fact]
    public void Break_in_for_loop_inside_a_while_loop()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let n = 0;
            while (n < 2) {
                for (let i = 0; i < 10; i++) { if (i == 1) break; n++; }
                n++;
            }
            print(n);
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["2"], result.Output);
    }

    [Fact]
    public void Break_outside_a_loop_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce("break;");

        Assert.True(result.HasError);
        Assert.Contains("Can't break outside", result.Errors);
    }

    [Fact]
    public void Break_in_a_function_inside_a_loop_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            while (true) {
                fun f() { break; }
                break;
            }
            """
        );

        Assert.True(result.HasError);
        Assert.Contains("Can't break outside", result.Errors);
    }

    [Fact]
    public void Break_inside_for_loop_body_is_allowed_at_top_level()
    {
        RunResult result = SmoltRunner.RunOnce("for (;;) break; print(1);");

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["1"], result.Output);
    }

    [Fact]
    public void Return_exits_from_inside_nested_loops()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun find() {
                for (let i = 0; i < 10; i++) {
                    let j = 0;
                    while (j < 10) {
                        if (i * j == 12) return i + j;
                        j++;
                    }
                }
                return -1;
            }
            print(find());
            """
        );

        Assert.Equal(["8"], result.Output);
    }

    [Fact]
    public void Recursion_works()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun fib(n) { if (n < 2) return n; return fib(n - 1) + fib(n - 2); }
            print(fib(15));
            """
        );

        Assert.Equal(["610"], result.Output);
    }

    [Fact]
    public void Unbounded_recursion_is_a_runtime_error()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun f(n) { return f(n + 1); }
            f(0);
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Stack overflow", result.Errors);
    }

    [Fact]
    public void Running_can_be_cancelled()
    {
        using CancellationTokenSource cts = new(TimeSpan.FromMilliseconds(200));
        SmoltRunner runner = new();

        RunResult result = runner.Run("while (true) {}", cts.Token);

        Assert.True(result.HasRuntimeError);
        Assert.Contains("cancelled", result.Errors);
    }
}
