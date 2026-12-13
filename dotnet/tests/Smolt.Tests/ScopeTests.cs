namespace Smolt.Tests;

public class ScopeTests
{
    [Fact]
    public void Closures_capture_variables()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun counter() {
                let n = 0;
                return lambda () { n++; return n; };
            }
            let c = counter();
            c();
            print(c());
            """
        );

        Assert.Equal(["2"], result.Output);
    }

    [Fact]
    public void Closure_binding_is_static()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let a = "global";
            {
                fun show() { print(a); }
                show();
                let a = "block";
                show();
            }
            """
        );

        Assert.Equal(["global", "global"], result.Output);
    }

    [Fact]
    public void Shadowing_in_nested_blocks()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let a = 1;
            {
                let a = 2;
                {
                    let a = 3;
                    print(a);
                }
                print(a);
            }
            print(a);
            """
        );

        Assert.Equal(["3", "2", "1"], result.Output);
    }

    [Fact]
    public void Assignment_to_outer_local_from_inner_block()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun f() {
                let a = 1;
                { let b = 2; { a = a + b; } }
                return a;
            }
            print(f());
            """
        );

        Assert.Equal(["3"], result.Output);
    }

    [Fact]
    public void Reading_local_in_its_own_initializer_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce("{ let a = a; }");

        Assert.True(result.HasError);
        Assert.Contains("Can't read local variable in its own initializer.", result.Errors);
    }

    [Fact]
    public void Redeclaring_a_local_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce("{ let a = 1; let a = 2; }");

        Assert.True(result.HasError);
    }

    [Fact]
    public void Redeclaring_a_global_is_allowed()
    {
        RunResult result = SmoltRunner.RunOnce("let a = 1; let a = 2; print(a);");

        Assert.Equal(["2"], result.Output);
    }

    [Fact]
    public void Many_locals_in_one_scope()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun f(a, b, c) {
                let d = 4; let e = 5; let g = 6; let h = 7; let i = 8;
                return a + b + c + d + e + g + h + i;
            }
            print(f(1, 2, 3));
            """
        );

        Assert.Equal(["36"], result.Output);
    }

    [Fact]
    public void Lambda_parameters_shadow_outer_variables()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let x = 10;
            let f = lambda (x) { return x * 2; };
            print(f(3));
            print(x);
            """
        );

        Assert.Equal(["6", "10"], result.Output);
    }

    [Fact]
    public void Redefined_global_is_seen_by_existing_functions()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let a = 1;
            fun f() { return a; }
            print(f());
            let a = 2;
            print(f());
            """
        );

        Assert.Equal(["1", "2"], result.Output);
    }

    [Fact]
    public void Function_from_an_earlier_run_sees_globals_defined_later()
    {
        SmoltRunner runner = new();
        runner.Run("fun f() { return later; }");
        runner.Run("let later = 5;");

        RunResult result = runner.Run("print(f());");

        Assert.Equal(["5"], result.Output);
    }

    [Fact]
    public void Global_used_before_definition_is_an_error_then_works_once_defined()
    {
        SmoltRunner runner = new();
        runner.Run("fun f() { return g; }");
        RunResult before = runner.Run("print(f());");
        runner.Run("let g = 1;");

        RunResult after = runner.Run("print(f());");

        Assert.True(before.HasRuntimeError);
        Assert.Equal(["1"], after.Output);
    }
}
