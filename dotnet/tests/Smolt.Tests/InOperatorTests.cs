namespace Smolt.Tests;

/// <summary>"x in xs": membership in a list or set, a key of a map, text in a string.</summary>
public class InOperatorTests
{
    private static string Print(string expression)
    {
        RunResult result = SmoltRunner.RunOnce($"print({expression});");
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return Assert.Single(result.Output);
    }

    [Theory]
    [InlineData("2 in [1, 2, 3]", "true")]
    [InlineData("5 in [1, 2, 3]", "false")]
    [InlineData("[1] in [[1], [2]]", "true")]
    [InlineData("\"a\" in Set([\"a\", \"b\"])", "true")]
    [InlineData("\"name\" in { name: \"Ada\" }", "true")]
    [InlineData("\"Ada\" in { name: \"Ada\" }", "false")]
    [InlineData("\"ell\" in \"hello\"", "true")]
    [InlineData("\"\" in \"hello\"", "true")]
    [InlineData("!(4 in [1, 2])", "true")]
    [InlineData("1 + 1 in [2]", "true")]
    [InlineData("2 in [2] == true", "true")]
    [InlineData("3 in [1, 2] or 1 in [1]", "true")]
    public void In_tests_membership(string expression, string expected)
    {
        Assert.Equal(expected, Print(expression));
    }

    [Theory]
    [InlineData("1 in 5", "'in' needs a list, set, map or string on the right, not a number.")]
    [InlineData("1 in \"123\"", "'in' a string needs a string on the left, not a number.")]
    public void In_on_something_else_is_an_error(string expression, string message)
    {
        RunResult result = SmoltRunner.RunOnce($"print({expression});");

        Assert.True(result.HasRuntimeError);
        Assert.Contains(message, result.Errors);
        Assert.Contains("[line 1]", result.Errors);
    }

    [Fact]
    public void A_for_in_loop_is_still_a_loop()
    {
        RunResult result = SmoltRunner.RunOnce("for (let x in [1, 2]) print(x in [2]);");

        Assert.Equal(["false", "true"], result.Output);
    }
}
