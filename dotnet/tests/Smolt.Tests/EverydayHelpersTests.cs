namespace Smolt.Tests;

/// <summary>The everyday string and list helpers, and two-name loops in collection-for.</summary>
public class EverydayHelpersTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private static string Print(string expression) => Assert.Single(Run($"print({expression});"));

    [Theory]
    [InlineData("\"  hi  \".trimStart() + \"!\"", "hi  !")]
    [InlineData("\"  hi  \".trimEnd() + \"!\"", "  hi!")]
    [InlineData("\"\".isEmpty()", "true")]
    [InlineData("\" \".isEmpty()", "false")]
    [InlineData("\"abc\".at(0)", "a")]
    [InlineData("\"abc\".at(-1)", "c")]
    [InlineData("\"a.b.c\".lastIndexOf(\".\")", "3")]
    [InlineData("\"a.b.c\".lastIndexOf(\"x\")", "-1")]
    [InlineData("\"one\\ntwo\\r\\nthree\\n\".lines()", "[\"one\", \"two\", \"three\"]")]
    [InlineData("\"\".lines()", "[]")]
    [InlineData("\"a\\n\\nb\".lines()", "[\"a\", \"\", \"b\"]")]
    public void String_helpers(string expression, string expected) =>
        Assert.Equal(expected, Print(expression));

    [Fact]
    public void Dedent_takes_off_the_shared_indent()
    {
        Assert.Equal(
            ["first", "  second", "third", "."],
            Run(
                """
                let text = "
                    first
                      second
                    third
                    "
                print(text.dedent() + ".")
                """
            )
        );
    }

    [Fact]
    public void A_string_index_out_of_range_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce("\"abc\".at(3)");

        Assert.Contains("String index 3 is out of range (length 3).", result.Errors);
    }

    [Theory]
    [InlineData("[1, 2, 3].first()", "1")]
    [InlineData("[1, 2, 3].last()", "3")]
    [InlineData("[].first()", "nil")]
    [InlineData("[].last()", "nil")]
    [InlineData("[1, 2, 3].take(2)", "[1, 2]")]
    [InlineData("[1, 2, 3].take(5)", "[1, 2, 3]")]
    [InlineData("[1, 2, 3].skip(2)", "[3]")]
    [InlineData("[1, 2, 3].skip(5)", "[]")]
    [InlineData("[[1, 2], 3, [4, [5]]].flatten()", "[1, 2, 3, 4, [5]]")]
    [InlineData("[1, 2].flatMap(x => [x, x * 10])", "[1, 10, 2, 20]")]
    [InlineData("[1, 2].flatMap(x => x + 1)", "[2, 3]")]
    [InlineData(
        "[\"ab\", \"c\", \"de\"].groupBy(w => w.length)",
        "Map {2: [\"ab\", \"de\"], 1: [\"c\"]}"
    )]
    [InlineData("[\"a\", \"b\", \"a\"].countBy(x => x)", "Map {\"a\": 2, \"b\": 1}")]
    [InlineData("[1, 5, 2, 8].partition(x => x > 3)", "[[5, 8], [1, 2]]")]
    public void List_helpers(string expression, string expected) =>
        Assert.Equal(expected, Print(expression));

    [Fact]
    public void A_partition_unpacks_into_two_names()
    {
        Assert.Equal(
            ["[5, 8]", "[1, 2]"],
            Run(
                """
                let [big, small] = [1, 5, 2, 8].partition(x => x > 3)
                print(big)
                print(small)
                """
            )
        );
    }

    [Fact]
    public void Collection_for_takes_a_position_and_an_item()
    {
        Assert.Equal(
            ["[\"0:a\", \"1:b\"]"],
            Run("print([for (let i, x in [\"a\", \"b\"]) \"${i}:${x}\"])")
        );
    }

    [Fact]
    public void Collection_for_takes_a_maps_key_and_value()
    {
        Assert.Equal(
            ["Map {\"b\": 4}"],
            Run(
                """
                let m = { a: 1, b: 2 }
                print({ for (let k, v in m) if (v > 1) [k]: v * 2 })
                """
            )
        );
    }

    [Fact]
    public void Collection_for_with_two_names_has_no_editor_problems()
    {
        AnalysisResultAssert(
            """
            let m = { a: 1 }
            let doubled = { for (let k, v in m) [k]: v * 2 }
            let pairs = [for (let i, x in [1]) [i, x]]
            print(doubled, pairs)
            """
        );
    }

    private static void AnalysisResultAssert(string source)
    {
        var analysis = SmoltLang.Analyze(source);
        Assert.Empty(analysis.Diagnostics);
        var service = new Smolt.Tooling.LanguageService(source, analysis);
        Assert.Empty(service.GetNameDiagnostics());
    }
}
