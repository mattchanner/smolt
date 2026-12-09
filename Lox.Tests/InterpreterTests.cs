namespace Lox.Tests;

public class InterpreterTests
{
    [Fact]
    public void Print_writes_value_to_stdout()
    {
        RunResult result = LoxRunner.RunOnce("print 1 + 2;");

        Assert.Equal(["3"], result.Output);
        Assert.False(result.HasError);
        Assert.False(result.HasRuntimeError);
    }

    [Fact]
    public void Base_calls_superclass_method()
    {
        RunResult result = LoxRunner.RunOnce("""
            class A { hi() { print "A"; } }
            class B < A { hi() { base.hi(); print "B"; } }
            B().hi();
            """);

        Assert.Equal(["A", "B"], result.Output);
        Assert.False(result.HasRuntimeError);
    }

    [Fact]
    public void Clock_is_available_as_a_global()
    {
        RunResult result = LoxRunner.RunOnce("print clock() > 0;");

        Assert.Equal(["true"], result.Output);
        Assert.False(result.HasRuntimeError);
    }

    [Fact]
    public void Math_native_functions_are_available()
    {
        RunResult result = LoxRunner.RunOnce("print Math.sqrt(16);");

        Assert.Equal(["4"], result.Output);
    }

    [Fact]
    public void Natives_survive_a_reset()
    {
        LoxRunner runner = new();
        runner.Lox.Reset();

        RunResult result = runner.Run("print Math.sqrt(9);");

        Assert.Equal(["3"], result.Output);
    }

    [Fact]
    public void Overloaded_native_functions_use_the_double_overload()
    {
        RunResult result = LoxRunner.RunOnce("print Math.abs(-2.5);");

        Assert.Equal(["2.5"], result.Output);
        Assert.False(result.HasRuntimeError);
    }

    [Fact]
    public void Successive_runs_keep_global_state()
    {
        LoxRunner runner = new();
        runner.Run("let a = 41;");

        RunResult result = runner.Run("print a + 1;");

        Assert.Equal(["42"], result.Output);
        Assert.False(result.HasRuntimeError);
    }

    [Fact]
    public void Successive_runs_clear_previous_errors()
    {
        LoxRunner runner = new();
        runner.Run("print undefinedThing;");

        RunResult result = runner.Run("print 1;");

        Assert.Equal(["1"], result.Output);
        Assert.False(result.HasRuntimeError);
    }

    [Fact]
    public void Reset_clears_global_state()
    {
        LoxRunner runner = new();
        runner.Run("let a = 1;");
        runner.Lox.Reset();

        RunResult result = runner.Run("print a;");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Undefined variable 'a'", result.Errors);
    }

    [Theory]
    [InlineData("1 <= 2", "true")]
    [InlineData("2 <= 2", "true")]
    [InlineData("3 <= 2", "false")]
    [InlineData("2 >= 2", "true")]
    [InlineData("1 < 2", "true")]
    [InlineData("2 > 2", "false")]
    public void Numeric_comparisons(string expression, string expected)
    {
        RunResult result = LoxRunner.RunOnce($"print {expression};");

        Assert.Equal([expected], result.Output);
    }

    [Fact]
    public void Increment_does_not_change_other_variables_sharing_the_value()
    {
        RunResult result = LoxRunner.RunOnce("""
            let a = 1;
            let b = a;
            a++;
            print a;
            print b;
            """);

        Assert.Equal(["2", "1"], result.Output);
    }

    [Fact]
    public void Decrement_does_not_change_other_variables_sharing_the_value()
    {
        RunResult result = LoxRunner.RunOnce("""
            let a = 5;
            let b = a;
            --a;
            print a;
            print b;
            """);

        Assert.Equal(["4", "5"], result.Output);
    }

    [Fact]
    public void Increment_does_not_change_the_literal_in_the_program()
    {
        RunResult result = LoxRunner.RunOnce("""
            fun f() { let x = 1; x++; return x; }
            print f();
            print f();
            """);

        Assert.Equal(["2", "2"], result.Output);
    }

    [Fact]
    public void Increment_updates_local_variables()
    {
        RunResult result = LoxRunner.RunOnce("""
            {
                let i = 0;
                ++i;
                i++;
                print i;
            }
            """);

        Assert.Equal(["2"], result.Output);
    }

    [Fact]
    public void Type_mismatch_is_reported_as_runtime_error_with_line()
    {
        RunResult result = LoxRunner.RunOnce("""
            let x = 1;
            print x - "a";
            """);

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Cannot apply operator '-'", result.Errors);
        Assert.Contains("[line 2]", result.Errors);
    }

    [Fact]
    public void Unknown_list_method_is_reported_with_line()
    {
        RunResult result = LoxRunner.RunOnce("""
            let l = [1];
            l.nope();
            """);

        Assert.True(result.HasRuntimeError);
        Assert.Contains("List does not contain a method named 'nope'", result.Errors);
        Assert.Contains("[line 2]", result.Errors);
    }

    [Fact]
    public void Lists_support_add_count_and_at()
    {
        RunResult result = LoxRunner.RunOnce("""
            let l = [1, 2];
            l.add(3);
            print l.count();
            print l.at(2);
            """);

        Assert.Equal(["3", "3"], result.Output);
    }

    [Fact]
    public void Lambda_with_more_than_255_parameters_reports_error()
    {
        string parameters = string.Join(", ", Enumerable.Range(0, 256).Select(i => $"p{i}"));

        RunResult result = LoxRunner.RunOnce($"let f = lambda ({parameters}) {{ return p0; }};");

        Assert.True(result.HasError);
        Assert.Contains("Can't have more than 255 parameters.", result.Errors);
    }

    [Fact]
    public void Native_constants_are_available()
    {
        RunResult result = LoxRunner.RunOnce("print Math.PI > 3.14 and Math.PI < 3.15;");

        Assert.Equal(["true"], result.Output);
        Assert.False(result.HasRuntimeError, result.Errors);
    }

    [Fact]
    public void Native_overloads_are_chosen_by_argument_count()
    {
        RunResult result = LoxRunner.RunOnce("""
            print Math.round(2.567);
            print Math.round(2.567, 2);
            """);

        Assert.Equal(["3", "2.57"], result.Output);
    }
}
