using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>{ key: value } map literals.</summary>
public class MapLiteralTests
{
    private static string[] Output(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    [Fact]
    public void Bare_names_strings_numbers_and_computed_keys()
    {
        Assert.Equal(
            ["Map {\"name\": \"Ada\", \"content-type\": \"json\", 3: \"three\", \"ab\": true}"],
            Output(
                """
                let a = "a";
                print({ name: "Ada", "content-type": "json", 3: "three", [a + "b"]: true });
                """
            )
        );
    }

    [Fact]
    public void An_empty_map_and_nested_values()
    {
        Assert.Equal(
            ["Map {}", "0", "2", "Ada"],
            Output(
                """
                let empty = {};
                print(empty);
                print(empty.count());
                let person = { name: "Ada", tags: ["x", "y"], address: { city: "London" } };
                print(person["tags"].count());
                print(person.get("name"));
                """
            )
        );
    }

    [Fact]
    public void Values_are_expressions_and_keys_keep_their_order()
    {
        Assert.Equal(
            ["[\"b\", \"a\"]", "3"],
            Output(
                """
                let n = 1;
                let m = {
                  b: n + 1,
                  a: (() => 3)()
                };
                print(m.keys());
                print(m["a"]);
                """
            )
        );
    }

    [Fact]
    public void A_later_key_replaces_an_earlier_one()
    {
        Assert.Equal(["Map {\"a\": 2}"], Output("print({ a: 1, a: 2 });"));
    }

    [Fact]
    public void A_brace_starting_a_statement_is_still_a_block()
    {
        Assert.Equal(["1"], Output("{ let x = 1; print(x); }"));
    }

    [Fact]
    public void Map_literals_go_to_modules()
    {
        Assert.Equal(
            ["{\"name\":\"Ada\",\"tags\":[1,2]}"],
            Output("""print(Json.stringify({ name: "Ada", tags: [1, 2] }));""")
        );
    }

    [Fact]
    public void Mistakes_are_syntax_errors()
    {
        Assert.Contains(
            "Expect ':' after a map key.",
            SmoltRunner.RunOnce("let m = { a 1 };").Errors
        );
        Assert.Contains("Expect a map key", SmoltRunner.RunOnce("let m = { +: 1 };").Errors);
        Assert.Contains("Expect '}' after map.", SmoltRunner.RunOnce("let m = { a: 1 ;").Errors);
    }

    [Fact]
    public void The_editor_knows_bare_keys_are_not_variables()
    {
        LanguageService service = LanguageService.Create("let m = { name: 1, size: name2 };");

        Diagnostic problem = Assert.Single(service.GetNameDiagnostics());
        Assert.Equal("'name2' isn't declared anywhere.", problem.Message);
        Assert.Equal("\"name\"", service.GetHover(1, 12)?.Title);
        Assert.Contains(
            LanguageService.Create("let m = { name: 1 };\nm.").GetCompletions(2, 3).Items,
            i => i.Label == "keys"
        );
    }
}
