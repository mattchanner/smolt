using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>List indexing: list[i], list[i] = v, list[i]++ and chained indexes.</summary>
public class IndexTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError, result.Errors);
        return result.Output;
    }

    private static RunResult Fail(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.True(result.HasError || result.HasRuntimeError, "expected an error");
        return result;
    }

    [Fact]
    public void Reads_an_item()
    {
        Assert.Equal(["3"], Run("let arr = [1, 2, 3]; print(arr[2]);"));
    }

    [Fact]
    public void Index_can_be_any_expression()
    {
        Assert.Equal(["30"], Run("let arr = [10, 20, 30]; let i = 1; print(arr[i + 1]);"));
    }

    [Fact]
    public void Indexes_chain()
    {
        Assert.Equal(["3"], Run("let grid = [[1, 2], [3, 4]]; print(grid[1][0]);"));
    }

    [Fact]
    public void A_list_literal_can_be_indexed()
    {
        Assert.Equal(["b"], Run("print([\"a\", \"b\"][1]);"));
    }

    [Fact]
    public void A_call_result_can_be_indexed()
    {
        Assert.Equal(["2"], Run("fun pair() { return [1, 2]; } print(pair()[1]);"));
    }

    [Fact]
    public void Members_of_an_item_can_be_used()
    {
        Assert.Equal(
            ["2"],
            Run("class P { init(x) { self.x = x; } } let ps = [P(1), P(2)]; print(ps[1].x);")
        );
    }

    [Fact]
    public void Assigns_an_item()
    {
        Assert.Equal(
            ["[1, 10, 3]", "10"],
            Run("let arr = [1, 2, 3]; let v = arr[1] = 10; print(arr); print(v);")
        );
    }

    [Fact]
    public void Assigns_a_nested_item()
    {
        Assert.Equal(
            ["[[1, 2], [9, 4]]"],
            Run("let grid = [[1, 2], [3, 4]]; grid[1][0] = 9; print(grid);")
        );
    }

    [Fact]
    public void Assignment_is_seen_through_other_variables()
    {
        Assert.Equal(["[0, 5]"], Run("let a = [0, 0]; let b = a; b[1] = 5; print(a);"));
    }

    [Fact]
    public void Increments_an_item()
    {
        Assert.Equal(
            ["1", "[2, 0]", "3", "[3, 0]", "[3, -1]"],
            Run(
                "let c = [1, 0]; print(c[0]++); print(c); print(++c[0]); print(c); c[1]--; print(c);"
            )
        );
    }

    [Fact]
    public void Not_and_minus_read_an_item_without_changing_it()
    {
        Assert.Equal(
            ["true", "-5", "[false, 5]"],
            Run("let c = [false, 5]; print(!c[0]); print(-c[1]); print(c);")
        );
    }

    [Fact]
    public void Index_is_evaluated_once_when_incrementing()
    {
        Assert.Equal(
            ["[1, 0]", "1"],
            Run(
                "let n = 0; fun next() { n = n + 1; return n - 1; } let c = [0, 0]; c[next()]++; print(c); print(n);"
            )
        );
    }

    [Fact]
    public void Out_of_range_is_a_runtime_error()
    {
        RunResult result = Fail("let arr = [1, 2];\nprint(arr[2]);");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("[line 2]", result.Errors);
        Assert.Contains("out of range", result.Errors);
    }

    [Fact]
    public void Assigning_out_of_range_is_a_runtime_error()
    {
        RunResult result = Fail("let arr = [];\narr[0] = 1;");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("[line 2]", result.Errors);
        Assert.Contains("out of range", result.Errors);
    }

    [Fact]
    public void Indexing_something_that_is_not_a_list_is_a_runtime_error()
    {
        RunResult result = Fail("let n = 12;\nprint(n[0]);");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("[line 2]", result.Errors);
        Assert.Contains("Only lists, maps and strings can be indexed.", result.Errors);
    }

    [Fact]
    public void Index_must_be_a_number()
    {
        RunResult result = Fail("let arr = [1];\nprint(arr[\"0\"]);");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("[line 2]", result.Errors);
    }

    [Fact]
    public void At_still_works()
    {
        Assert.Equal(["2"], Run("let arr = [1, 2]; print(arr.at(1));"));
    }

    [Fact]
    public void Missing_close_bracket_is_a_syntax_error()
    {
        RunResult result = Fail("let arr = [1];\nprint(arr[0);");

        Assert.False(result.HasRuntimeError);
        Assert.Contains("Expect ']' after index.", result.Errors);
    }

    [Fact]
    public void Index_target_resolves_local_variables()
    {
        Assert.Equal(["[7]"], Run("{ let arr = [0]; let i = 0; arr[i] = 7; print(arr); }"));
    }

    [Fact]
    public void Item_of_a_list_of_instances_offers_the_class_members()
    {
        string source =
            "class P { init(x) { self.x = x; } show() { } }\nlet ps = [P(1), P(2)];\nps[0].";
        LanguageService service = LanguageService.Create(source);

        CompletionResult result = service.GetCompletions(3, 7);

        Assert.True(result.IsMemberCompletion);
        Assert.Equal(["show", "x"], result.Items.Select(i => i.Label).Order().ToArray());
    }

    [Fact]
    public void Item_of_a_nested_list_offers_list_methods()
    {
        LanguageService service = LanguageService.Create("let grid = [[1], [2]];\ngrid[0].");

        CompletionResult result = service.GetCompletions(2, 9);

        Assert.True(result.IsMemberCompletion);
        Assert.Contains("count", result.Items.Select(i => i.Label));
    }
}
