namespace Smolt.Tests;

/// <summary>findIndex, sum, min, max, unique, chunk, zip and repeat on lists.</summary>
public class ListHelperTests
{
    private static string[] Output(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError, result.Errors);
        return result.Output;
    }

    private static string Error(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.True(result.HasError || result.HasRuntimeError, "expected an error");
        return result.Errors;
    }

    [Theory]
    [InlineData("[5, 6, 7].findIndex(x => x > 5)", "1")]
    [InlineData("[5, 6, 7].findIndex(x => x > 9)", "-1")]
    [InlineData("[3, 1, 2].sum()", "6")]
    [InlineData("[0.1, 0.2].sum()", "0.3")]
    [InlineData("[].sum()", "0")]
    [InlineData("[3, 1, 2].min()", "1")]
    [InlineData("[3, 1, 2].max()", "3")]
    [InlineData("[\"pear\", \"fig\"].min()", "fig")]
    [InlineData("[].min()", "nil")]
    [InlineData("[\"bb\", \"a\", \"cc\"].max(w => w.length())", "bb")]
    [InlineData("[\"bb\", \"a\", \"cc\"].min(w => w.length())", "a")]
    [InlineData("[1, 2, 1, 3, 2].unique()", "[1, 2, 3]")]
    [InlineData("[[1], [1], [2]].unique()", "[[1], [2]]")]
    [InlineData("range(5).chunk(2)", "[[0, 1], [2, 3], [4]]")]
    [InlineData("[].chunk(3)", "[]")]
    [InlineData("[1, 2, 3].zip([\"a\", \"b\"])", "[[1, \"a\"], [2, \"b\"]]")]
    [InlineData("[1, 2].zip(Set(\"x\".chars()))", "[[1, \"x\"]]")]
    [InlineData("[0].repeat(3)", "[0, 0, 0]")]
    [InlineData("[1, 2].repeat(2)", "[1, 2, 1, 2]")]
    [InlineData("[1].repeat(0)", "[]")]
    public void Helpers_give_new_values(string expression, string expected)
    {
        Assert.Equal([expected], Output($"print({expression})"));
    }

    [Fact]
    public void Repeat_shares_the_items_it_repeats()
    {
        Assert.Equal(
            ["[[1], [1]]"],
            Output("let grid = [[]].repeat(2)\ngrid[0].add(1)\nprint(grid)")
        );
    }

    [Fact]
    public void Max_keeps_the_first_of_equal_items()
    {
        Assert.Equal(["ab"], Output("print([\"ab\", \"cd\"].max(w => w.length()))"));
    }

    [Theory]
    [InlineData("[1, \"a\"].sum()", "sum() needs numbers, but item 1 is string.")]
    [InlineData("[1].chunk(0)", "The size must be at least 1, not 0.")]
    [InlineData("[1].repeat(-1)", "The count can't be negative.")]
    [InlineData("[1, \"a\"].max()", "")]
    public void Bad_uses_are_errors(string expression, string message)
    {
        Assert.Contains(message, Error($"print({expression})"));
    }
}
