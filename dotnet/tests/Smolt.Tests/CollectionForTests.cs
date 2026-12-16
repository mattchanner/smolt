using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>"for" and "if" inside list and map literals: [for (let x in xs) if (x > 0) x * 2].</summary>
public class CollectionForTests
{
    private static string[] Output(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private static string Error(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.True(result.HasError || result.HasRuntimeError, "expected an error");
        return result.Errors;
    }

    private static (LanguageService Service, int Line, int Column) At(string marked)
    {
        int index = marked.IndexOf("@@", StringComparison.Ordinal);
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        return (LanguageService.Create(marked.Remove(index, 2)), line, column);
    }

    [Theory]
    [InlineData("[for (let x in [1, 2, 3]) x * 2]", "[2, 4, 6]")]
    [InlineData("[for (let x in [1, -2, 3]) if (x > 0) x]", "[1, 3]")]
    [InlineData("[for (let x in [1, 2, 3]) if (x % 2 == 0) x else -x]", "[-1, 2, -3]")]
    [InlineData("[0, for (let x in [1, 2]) x, 9]", "[0, 1, 2, 9]")]
    [InlineData(
        "[for (let x in range(3)) for (let y in range(x)) [x, y]]",
        "[[1, 0], [2, 0], [2, 1]]"
    )]
    [InlineData("[for (let x in [1, 2]) ...[x, x]]", "[1, 1, 2, 2]")]
    [InlineData("[if (true) 1, if (false) 2]", "[1]")]
    [InlineData(
        "[for (let [k, v] in { a: 1, b: 2 }.entries()) \"${k}=${v}\"]",
        "[\"a=1\", \"b=2\"]"
    )]
    [InlineData("[for (let c in \"abc\") c.upper()]", "[\"A\", \"B\", \"C\"]")]
    [InlineData("[for (let k in { a: 1, b: 2 }) k]", "[\"a\", \"b\"]")]
    [InlineData("[for (let x in []) x]", "[]")]
    public void A_list_can_be_built_with_for_and_if(string list, string expected)
    {
        Assert.Equal([expected], Output($"print({list})"));
    }

    [Theory]
    [InlineData("{ for (let u in users) [u.id]: u.name }", "Map {1: \"Ada\", 2: \"Bo\"}")]
    [InlineData("{ for (let u in users) if (u.id > 1) [u.name]: u.id }", "Map {\"Bo\": 2}")]
    [InlineData(
        "{ first: 0, for (let u in users) ...{ [u.name]: true }, last: 9 }",
        "Map {\"first\": 0, \"Ada\": true, \"Bo\": true, \"last\": 9}"
    )]
    [InlineData(
        "{ for (let u in users) for (let c in u.name) [c]: u.id }",
        "Map {\"A\": 1, \"d\": 1, \"a\": 1, \"B\": 2, \"o\": 2}"
    )]
    public void A_map_can_be_built_with_for_and_if(string map, string expected)
    {
        Assert.Equal(
            [expected],
            Output(
                $"let users = [{{ id: 1, name: \"Ada\" }}, {{ id: 2, name: \"Bo\" }}]\nprint({map})"
            )
        );
    }

    [Fact]
    public void Each_pass_has_its_own_variable_for_closures()
    {
        Assert.Equal(
            ["[0, 1, 2]"],
            Output("let fs = [for (let i in range(3)) () => i]\nprint([for (let f in fs) f()])")
        );
    }

    [Fact]
    public void The_loop_variable_is_only_seen_inside()
    {
        Assert.Contains(
            "Undefined variable 'x'",
            Error("let xs = [for (let x in [1]) x]\nprint(x)")
        );
    }

    [Fact]
    public void A_set_can_be_made_from_one()
    {
        Assert.Equal(
            ["Set {\"h\", \"e\", \"l\", \"o\"}"],
            Output("print(Set([for (let c in \"hello\") c]))")
        );
    }

    [Fact]
    public void Patterns_take_items_apart()
    {
        Assert.Equal(
            ["[3, 7]"],
            Output("data class P(x, y)\nprint([for (let P(a, b) in [P(1, 2), P(3, 4)]) a + b])")
        );
    }

    [Fact]
    public void Looping_over_something_that_isnt_a_collection_is_an_error()
    {
        Assert.Contains(
            "Can only loop over a list, set, map, string, generator or an instance with iterate(), not a number.",
            Error("print([for (let x in 5) x])")
        );
    }

    [Fact]
    public void The_for_needs_let()
    {
        Assert.Contains(
            "Expect 'let' after 'for (' in a list or map",
            Error("print([for (x in [1]) x])")
        );
    }

    [Fact]
    public void A_step_limit_stops_a_long_one()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter()) { MaxSteps = 1000 };
        smolt.Run("let xs = [for (let x in range(100000)) x]");
        Assert.Contains("steps", smolt.Diagnostics.Single().Message);
    }

    [Fact]
    public void The_formatter_keeps_a_space_after_the_for()
    {
        string source =
            "let pairs = [for (let x in range(3)) [x, x]]\nlet m = { for (let x in range(3)) [x]: x }\n";
        Assert.Equal(source, Formatter.Format(source));
    }

    // ---- Tooling ----

    [Fact]
    public void The_loop_variable_completes_inside()
    {
        var (service, line, column) = At("let total = [for (let price in [1, 2]) pr@@]");
        Assert.Contains("price", service.GetCompletions(line, column).Items.Select(i => i.Label));
    }

    [Fact]
    public void The_loop_variable_has_no_editor_problems()
    {
        LanguageService service = LanguageService.Create(
            "let users = [{ id: 1 }]\nlet m = { for (let u in users) if (u.id > 0) [u.id]: u }\nprint(m)"
        );
        Assert.Empty(service.Analysis.Diagnostics);
        Assert.Empty(service.GetNameDiagnostics());
    }

    [Fact]
    public void Renaming_the_loop_variable_changes_its_uses()
    {
        var (service, line, column) = At("let xs = [for (let @@x in [1]) if (x > 0) x * 2]");
        RenameResult result = service.Rename(line, column, "n");
        Assert.Null(result.Error);
        Assert.Equal(3, result.Locations.Count);
    }
}
