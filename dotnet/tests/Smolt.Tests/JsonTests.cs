namespace Smolt.Tests;

/// <summary>Json.parse and Json.stringify.</summary>
public class JsonTests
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
        Assert.True(result.HasRuntimeError, "expected a runtime error");
        return result.Errors;
    }

    [Fact]
    public void Parse_makes_maps_lists_and_nil()
    {
        Assert.Equal(
            ["Map {\"name\": \"Ada\", \"age\": 36, \"tags\": [\"x\", true, nil], \"pi\": 3.5}"],
            Output(
                """print(Json.parse("{\"name\": \"Ada\", \"age\": 36, \"tags\": [\"x\", true, null], \"pi\": 3.5}"));"""
            )
        );
    }

    [Fact]
    public void Parsed_values_are_ordinary_values()
    {
        Assert.Equal(
            ["Ada", "37", "2", "number"],
            Output(
                """
                let person = Json.parse("{\"name\": \"Ada\", \"age\": 36, \"tags\": [1, 2]}");
                print(person["name"]);
                print(person["age"] + 1);
                print(person["tags"].count());
                print(type(Json.parse("12")));
                """
            )
        );
    }

    [Fact]
    public void Bad_json_gives_its_line_and_column()
    {
        string errors = Error("""Json.parse("{\n  \"a\": 1\n  \"b\": 2\n}");""");

        Assert.Contains("JSON error at line 3, column 3:", errors);
        Assert.DoesNotContain("LineNumber", errors);
    }

    [Fact]
    public void Bad_json_can_be_caught()
    {
        Assert.Equal(
            ["caught"],
            Output("""try { Json.parse("[1,"); } catch (e) { print("caught"); }""")
        );
    }

    [Fact]
    public void Stringify_writes_compact_json()
    {
        Assert.Equal(
            ["{\"name\":\"Ada\",\"scores\":[1,2.5,true,null],\"tags\":[\"x\"],\"é\":\"ü\"}"],
            Output(
                """
                let m = Map();
                m["name"] = "Ada";
                m["scores"] = [1, 2.5, true, nil];
                m["tags"] = Set(["x"]);
                m["é"] = "ü";
                print(Json.stringify(m));
                """
            )
        );
    }

    [Fact]
    public void Stringify_indents_when_asked()
    {
        RunResult result = SmoltRunner.RunOnce(
            """print(Json.stringify(Map([["a", [1, 2]]]), 2));"""
        );

        Assert.Equal(["{", "  \"a\": [", "    1,", "    2", "  ]", "}"], result.Output);
    }

    [Fact]
    public void Parse_and_stringify_round_trip()
    {
        Assert.Equal(
            ["{\"a\":[1,{\"b\":null}],\"c\":\"d\"}"],
            Output(
                """print(Json.stringify(Json.parse("{ \"a\": [1, {\"b\": null}], \"c\": \"d\" }")));"""
            )
        );
    }

    [Fact]
    public void Values_json_cannot_hold_are_errors()
    {
        Assert.Contains(
            "A function can't be written as JSON.",
            Error("Json.stringify([() => 1]);")
        );
        Assert.Contains(
            "Expected a map with string keys but found the key 1.",
            Error("Json.stringify(Map([[1, 2]]));")
        );
        Assert.Contains(
            "A list or map that holds itself can't be written as JSON.",
            Error("let xs = []; xs.add(xs); Json.stringify(xs);")
        );
        Assert.Contains("JSON has no way to write NaN.", Error("Json.stringify(0 / 0);"));
    }
}
