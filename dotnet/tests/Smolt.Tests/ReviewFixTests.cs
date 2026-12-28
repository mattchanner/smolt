namespace Smolt.Tests;

/// <summary>
/// Instances and dates as JSON, characters outside the basic plane kept whole, and loops over
/// range(...) that count instead of making the list.
/// </summary>
public class ReviewFixTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private static string Error(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.True(result.HasRuntimeError);
        return result.Errors;
    }

    [Fact]
    public void Json_writes_instances_as_their_fields_and_dates_as_text()
    {
        Assert.Equal(
            [
                """{"sku":"tea","qty":2}""",
                """[{"id":1,"lines":[{"sku":"a","qty":1}]}]""",
                "\"2024-01-02T03:04:05Z\"",
            ],
            Run(
                """
                data class Line(sku, qty)
                class Order {
                    _secret = "hidden"
                    init(id) {
                        self.id = id
                        self.lines = [Line("a", 1)]
                    }
                    total { return 5 }
                }
                print(Json.stringify(Line("tea", 2)))
                print(Json.stringify([Order(1)]))
                print(Json.stringify(Date.of(2024, 1, 2, 3, 4, 5)))
                """
            )
        );
    }

    [Fact]
    public void Json_names_what_it_cannot_write()
    {
        Assert.Contains(
            "An instance of Node that holds itself can't be written as JSON.",
            Error("class Node {}\nlet n = Node()\nn.next = [n]\nJson.stringify(n)")
        );
        Assert.Contains("A function can't be written as JSON.", Error("Json.stringify(() => 1)"));
        Assert.Contains(
            "An error can't be written as JSON.",
            Error("Json.stringify(Error(\"x\"))")
        );
    }

    [Fact]
    public void Characters_outside_the_basic_plane_stay_whole()
    {
        Assert.Equal(
            ["👍", "a", "[\"👍\", \"a\"]", "[\"a\", \"👍\"]", "[\"👍\"]", "0 👍", "1 b", "3"],
            Run(
                """
                for (let c in "👍a") print(c)
                print("👍a".chars())
                print("a👍".split(""))
                print([for (let c in "👍") c])
                for (let i, c in "👍b") print(i, c)
                print("👍a".length)
                """
            )
        );
    }

    [Theory]
    [InlineData("range(3)")]
    [InlineData("range(2, 5)")]
    [InlineData("range(5, 0, -2)")]
    [InlineData("range(0, 7, 3)")]
    [InlineData("range(0)")]
    [InlineData("range(3, 1)")]
    [InlineData("range(0, 1, 0.25)")]
    [InlineData("range(0.5, 3)")]
    [InlineData("range(2 ** 60, 2 ** 60 + 2)")]
    [InlineData("range(end: 2)", false)]
    [InlineData("range(...[1, 3])")]
    public void A_loop_over_range_has_the_items_of_its_list(string range, bool runs = true)
    {
        string source = $$"""
            let seen = []
            for (let i in {{range}}) seen.add(i)
            fun steps() { for (let i in {{range}}) yield i }
            let list = {{range}}
            print(seen == list, [for (let i in {{range}}) i] == list, steps().toList() == list)
            """;
        if (runs)
            Assert.Equal(["true true true"], Run(source));
        else
            Assert.True(SmoltRunner.RunOnce(source).HasRuntimeError);
    }

    [Fact]
    public void A_loop_over_range_makes_no_list()
    {
        StringWriter output = new();
        SmoltLang smolt = new(output, output) { MaxMemory = 4_000_000 };
        smolt.Run(
            "for (let i in range(1000000000)) { if (i == 3) { print(i)\nbreak } }\nlet n = [for (let i in range(3)) i]\nprint(n)"
        );
        Assert.Equal(
            ["3", "[0, 1, 2]"],
            output.ToString().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
        );
    }

    [Fact]
    public void A_loop_over_range_reports_the_same_errors_and_a_shadowed_range_is_called()
    {
        Assert.Contains(
            "The step of a range can't be 0.",
            Error("for (let i in range(1, 2, 0)) {}")
        );
        Assert.Contains(
            "Expected a number but got a string.",
            Error("for (let i in range(\"a\")) {}")
        );
        Assert.Contains(
            "Expected 1, 2 or 3 arguments but got 0.",
            Error("for (let i in range()) {}")
        );
        Assert.Equal(
            ["x"],
            Run("fun f() {\n let range = n => [\"x\"]\n for (let i in range(3)) print(i)\n}\nf()")
        );
    }
}
