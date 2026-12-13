namespace Smolt.Tests;

public class InterpolationTests
{
    [Fact]
    public void Values_are_put_into_the_string_in_their_printed_form()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let name = "Ada"; let items = [1, "two"];
            print("Hello, ${name}! ${1 + 2} items: ${items} ${nil} ${true}");
            """
        );

        Assert.Equal(["Hello, Ada! 3 items: [1, \"two\"] nil true"], result.Output);
        Assert.False(result.HasError, result.Errors);
    }

    [Fact]
    public void An_interpolation_can_start_or_end_the_string_or_stand_alone()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let n = 4; let list = [1];
            print("${n} apples");
            print("apples: ${n}");
            print("${list}" + "!");
            print(type("${n}"));
            """
        );

        Assert.Equal(["4 apples", "apples: 4", "[1]!", "string"], result.Output);
    }

    [Fact]
    public void Expressions_inside_can_use_braces_strings_and_further_interpolation()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let m = Map(); m["k"] = "v";
            let f = (x) => { return x * 2; };
            print("map ${m["k"]}, call ${f(3)}, nested ${"inner ${1 + 1}"}");
            """
        );

        Assert.Equal(["map v, call 6, nested inner 2"], result.Output);
        Assert.False(result.HasError, result.Errors);
    }

    [Fact]
    public void A_dollar_sign_can_be_escaped()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            print("costs \${price} or $5");
            """
        );

        Assert.Equal(["costs ${price} or $5"], result.Output);
    }

    [Fact]
    public void An_unclosed_interpolation_is_reported()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            print("a ${1 + 2");
            """
        );

        Assert.True(result.HasError);
    }

    [Fact]
    public void An_empty_interpolation_is_reported()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            print("a ${} b");
            """
        );

        Assert.True(result.HasError);
        Assert.Contains("Expect an expression inside ${...}", result.Errors);
    }

    [Fact]
    public void Errors_inside_point_at_the_right_line()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let x = 1;
            print("value: ${x.missing}");
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("line 2", result.Errors);
    }
}
