using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>"let [first, ...rest] = list" and "let { name, ...others } = map": rest patterns.</summary>
public class RestPatternTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    [Fact]
    public void A_list_rest_takes_the_items_left_over()
    {
        Assert.Equal(
            ["1", "[2, 3]", "[]"],
            Run(
                """
                let [first, ...rest] = [1, 2, 3]
                print(first)
                print(rest)
                let [only, ...none] = [1]
                print(none)
                """
            )
        );
    }

    [Fact]
    public void A_list_rest_needs_at_least_the_items_before_it()
    {
        RunResult result = SmoltRunner.RunOnce("let [a, b, ...rest] = [1]");
        Assert.True(result.HasRuntimeError);
        Assert.Contains("Expected a list of at least 2 items to unpack but got 1", result.Errors);
    }

    [Fact]
    public void An_underscore_rest_ignores_the_items_left_over()
    {
        Assert.Equal(
            ["1"],
            Run(
                """
                let [first, ..._] = [1, 2, 3]
                print(first)
                """
            )
        );
    }

    [Fact]
    public void A_map_rest_takes_the_keys_not_named()
    {
        Assert.Equal(
            ["Ada", "Map {\"email\": \"ada@example.com\", \"age\": 36}", "Map {}"],
            Run(
                """
                let { name, ...others } = { name: "Ada", email: "ada@example.com", age: 36 }
                print(name)
                print(others)
                let { id: key, ...nothing } = { id: 1 }
                print(nothing)
                """
            )
        );
    }

    [Fact]
    public void A_map_rest_of_an_instance_takes_the_other_fields_as_a_map()
    {
        Assert.Equal(
            ["1", "Map {\"y\": 2, \"z\": 3}"],
            Run(
                """
                class Point { init(x, y, z) { self.x = x; self.y = y; self.z = z } }
                let { x, ...others } = Point(1, 2, 3)
                print(x)
                print(others)
                """
            )
        );
    }

    [Fact]
    public void Rest_patterns_work_in_match_arms_and_for_loops()
    {
        Assert.Equal(
            ["empty", "one: 1", "1 then 2 more", "a [1, 2]", "b []"],
            Run(
                """
                fun describe(list) {
                    return match (list) {
                        [] => "empty"
                        [x] => "one: ${x}"
                        [x, ...more] => "${x} then ${more.count()} more"
                    }
                }
                print(describe([]))
                print(describe([1]))
                print(describe([1, 2, 3]))
                for (let [name, ...values] in [["a", 1, 2], ["b"]]) print("${name} ${values}")
                """
            )
        );
    }

    [Fact]
    public void A_rest_must_come_last_and_only_once()
    {
        RunResult result = SmoltRunner.RunOnce("let [...rest, last] = [1, 2]");
        Assert.True(result.HasError);
        Assert.Contains("The '...' pattern must be the last.", result.Errors);

        result = SmoltRunner.RunOnce("let { ...rest, name } = { name: 1 }");
        Assert.True(result.HasError);
        Assert.Contains("The '...' pattern must be the last.", result.Errors);
    }

    [Fact]
    public void A_rest_takes_a_name_or_underscore()
    {
        RunResult result = SmoltRunner.RunOnce("let [first, ...[a, b]] = [1, 2, 3]");
        Assert.True(result.HasError);
        Assert.Contains("Expect a name or '_' after '...' in a pattern.", result.Errors);
    }

    [Fact]
    public void The_formatter_keeps_the_dots_against_the_name()
    {
        Assert.Equal(
            "let [first, ...rest] = list\nlet { name, ...others } = user\n",
            Formatter.Format("let [ first,...rest ] = list\nlet {name,  ...others} = user\n")
        );
    }

    [Fact]
    public void The_outline_lists_a_rest_name()
    {
        var outline = LanguageService.Create("let [first, ...rest] = [1, 2]").GetOutline();
        Assert.Equal(["first", "rest"], outline.Select(item => item.Name));
    }
}
