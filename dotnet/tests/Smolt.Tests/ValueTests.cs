using System.Globalization;

namespace Smolt.Tests;

public class ValueTests
{
    [Theory]
    [InlineData("true", "true")]
    [InlineData("false", "false")]
    [InlineData("nil", "nil")]
    [InlineData("1 == 1", "true")]
    [InlineData("2.5", "2.5")]
    [InlineData("10 / 4", "2.5")]
    [InlineData("\"hi\" + \"!\"", "hi!")]
    public void Print_formats_values(string expression, string expected)
    {
        RunResult result = SmoltRunner.RunOnce($"print({expression});");

        Assert.Equal([expected], result.Output);
    }

    [Fact]
    public void Numbers_are_parsed_and_printed_independently_of_culture()
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            RunResult result = SmoltRunner.RunOnce("print(2.5 + 1);");

            Assert.Equal(["3.5"], result.Output);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void Uninitialized_variable_equals_nil()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let x;
            print(x == nil);
            print(x);
            """
        );

        Assert.Equal(["true", "nil"], result.Output);
    }

    [Fact]
    public void Function_without_return_returns_nil()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun f() {}
            fun g() { return; }
            print(f() == nil);
            print(g() == nil);
            """
        );

        Assert.Equal(["true", "true"], result.Output);
    }

    [Fact]
    public void Arithmetic_on_nil_is_a_runtime_error()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let x;
            print(x + 1);
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("[line 2]", result.Errors);
    }

    [Fact]
    public void Property_access_on_nil_is_a_runtime_error()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let x;
            x.y;
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Can't read", result.Errors);
    }

    [Theory]
    [InlineData("10 % 3 * 2", "2")]
    [InlineData("2 * 10 % 3", "2")]
    [InlineData("2 ^ 3 ^ 2", "512")]
    [InlineData("-2 ^ 2", "-4")]
    [InlineData("2 ^ -1", "0.5")]
    [InlineData("2 * 3 ^ 2", "18")]
    [InlineData("2 ** 3 ** 2", "512")]
    [InlineData("-2 ** 2", "-4")]
    [InlineData("2 * 3 ** 2", "18")]
    [InlineData("2 ** 3 ^ 2", "512")]
    [InlineData("1 + 2 * 3", "7")]
    public void Operator_precedence_and_associativity(string expression, string expected)
    {
        RunResult result = SmoltRunner.RunOnce($"print({expression});");

        Assert.Equal([expected], result.Output);
        Assert.False(result.HasError, result.Errors);
    }

    [Fact]
    public void Postfix_increment_returns_the_old_value()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let a = 1;
            print(a++);
            print(a);
            let b = 5;
            print(b--);
            print(b);
            """
        );

        Assert.Equal(["1", "2", "5", "4"], result.Output);
    }

    [Fact]
    public void Prefix_increment_returns_the_new_value()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let a = 1;
            print(++a);
            print(--a);
            """
        );

        Assert.Equal(["2", "1"], result.Output);
    }

    [Fact]
    public void Increment_of_a_non_variable_is_a_parse_error()
    {
        RunResult result = SmoltRunner.RunOnce("print(++1);");

        Assert.True(result.HasError);
        Assert.Contains("Invalid increment target", result.Errors);
    }

    [Fact]
    public void Set_expression_evaluates_to_the_assigned_value()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class A {}
            let a = A();
            print(a.x = 3);
            """
        );

        Assert.Equal(["3"], result.Output);
    }

    [Fact]
    public void Lambdas_and_natives_print_readably()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            print(lambda () {});
            print(clock);
            print(Math.sqrt);
            fun f() {}
            print(f);
            """
        );

        Assert.Equal(["<lambda>", "<native fn>", "<native fn>", "<fn f>"], result.Output);
    }

    [Fact]
    public void Same_native_instance_is_equal_to_itself()
    {
        RunResult result = SmoltRunner.RunOnce("print(Math == Math);");

        Assert.Equal(["true"], result.Output);
    }

    [Fact]
    public void Lists_compare_by_contents()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            print([1, 2] == [1, 2]);
            print([1, 2] == [1, 3]);
            print([1, 2] != [1, 2]);
            """
        );

        Assert.Equal(["true", "false", "false"], result.Output);
    }

    [Theory]
    [InlineData("\"n=\" + 1", "n=1")]
    [InlineData("1 + \"px\"", "1px")]
    [InlineData("\"x\" + 2.5", "x2.5")]
    [InlineData("\"ok: \" + true", "ok: true")]
    [InlineData("\"v=\" + nil", "v=nil")]
    [InlineData("\"list \" + [1, 2]", "list [1, 2]")]
    [InlineData("1 + 2 + \"!\"", "3!")]
    [InlineData("\"!\" + 1 + 2", "!12")]
    public void Plus_with_a_string_converts_the_other_operand(string expression, string expected)
    {
        RunResult result = SmoltRunner.RunOnce($"print({expression});");

        Assert.Equal([expected], result.Output);
        Assert.False(result.HasRuntimeError, result.Errors);
    }

    [Fact]
    public void Plus_with_a_string_uses_class_and_instance_text()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Point {}
            print("p: " + Point());
            print("c: " + Point);
            """
        );

        Assert.Equal(["p: Point instance", "c: <class Point>"], result.Output);
    }

    [Fact]
    public void Plus_without_strings_still_rejects_mismatched_types()
    {
        RunResult result = SmoltRunner.RunOnce("print(1 + true);");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Cannot apply operator '+'", result.Errors);
    }

    [Fact]
    public void List_plus_string_appends_the_string()
    {
        RunResult result = SmoltRunner.RunOnce("print([1] + \"a\");");

        Assert.Equal(["[1, \"a\"]"], result.Output);
    }

    [Theory]
    [InlineData("1.000001 == 1.000002", "false")]
    [InlineData("1.000001 != 1.000002", "true")]
    [InlineData("0.1 + 0.2 == 0.3", "true")]
    [InlineData("1 == 1.0", "true")]
    [InlineData("0 == -0", "true")]
    public void Number_equality_is_exact(string expression, string expected)
    {
        RunResult result = SmoltRunner.RunOnce($"print({expression});");

        Assert.Equal([expected], result.Output);
    }

    [Fact]
    public void Lists_with_nearly_equal_numbers_are_not_equal()
    {
        RunResult result = SmoltRunner.RunOnce("print([1.000001] == [1.000002]);");

        Assert.Equal(["false"], result.Output);
    }

    [Theory]
    [InlineData("[]", "[]")]
    [InlineData("[1, 2, 3]", "[1, 2, 3]")]
    [InlineData("[\"a\", nil, true]", "[\"a\", nil, true]")]
    [InlineData("[[1, 2], [3]]", "[[1, 2], [3]]")]
    [InlineData("[1.5]", "[1.5]")]
    public void Lists_print_as_their_contents(string expression, string expected)
    {
        RunResult result = SmoltRunner.RunOnce($"print({expression});");

        Assert.Equal([expected], result.Output);
    }
}
