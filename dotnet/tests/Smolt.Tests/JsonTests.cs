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
                print(person["tags"].count);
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

    [Fact]
    public void Parse_reads_numbers_exactly_either_side_of_a_long()
    {
        Assert.Equal(
            [
                "[0, -7, 123456789012345678, -123456789012345678, 1234567890123456789, 99999999999999999999999, 2.5, -0.125, 1000, 1E-05]",
                "number",
            ],
            Output(
                """
                let xs = Json.parse("[0, -0, -7, 123456789012345678, -123456789012345678, 1234567890123456789, 99999999999999999999999, 2.5, -0.125, 1e3, 1e-5]")
                xs.remove(1)
                print(xs)
                print(type(xs[6]))
                """
            )
        );
        Assert.Equal(
            ["true"],
            Output(
                "print(Json.parse(\"[123456789012345678901234567890]\")[0] == 123456789012345678901234567890)"
            )
        );
    }

    [Fact]
    public void Parse_keeps_the_last_of_a_repeated_key()
    {
        Assert.Equal(["Map {\"a\": 2}"], Output("""print(Json.parse("{\"a\": 1, \"a\": 2}"))"""));
    }

    [Fact]
    public void Parse_refuses_what_follows_a_value_and_empty_text()
    {
        Assert.Contains("JSON error at line 1, column", Error("""Json.parse("[1] 2")"""));
        Assert.Contains("JSON error at line 1, column", Error("""Json.parse("{} x")"""));
        Assert.Contains("JSON error", Error("""Json.parse("")"""));
        Assert.Contains("JSON error", Error("""Json.parse("   ")"""));
    }

    [Fact]
    public void Parsed_lists_are_the_scripts_own()
    {
        Assert.Equal(
            ["[1, 2, 3]", "[1, 2]"],
            Output(
                """
                let text = "[1, 2]"
                let a = Json.parse(text)
                let b = Json.parse(text)
                a.add(3)
                print(a)
                print(b)
                """
            )
        );
    }

    [Fact]
    public void Stringify_writes_numbers_text_sets_and_enums_as_before()
    {
        // The output of Json before it wrote Smolt values directly, kept exactly.
        Assert.Equal(
            [
                """{"price":2.5,"tiny":0.00001,"third":0.3333333333333333333333333333,"whole":120,"big":123456789012345678901234567890,"neg":-0.125,"d":0.3,"f":1.4142135623730951,"members":[1,2,"x"],"status":"Shipped","text":"quote \" slash \\ tab \t newline \n é \uD83D\uDE00 <tag> & 'apos'","key with \"quotes\"":[null,true,false],"nested":[{"a":1},{"a":1},{"a":"a"}]}""",
                """Map {"kéy": "vé", "\n": ["a", "a", "a"], "é": "😀"}""",
                "[1.5,100,0.0000001,0,0,12345678901234567890123]",
            ],
            Output(
                """
                enum Status { Pending, Shipped }
                let data = {
                    price: 2.50,
                    tiny: 0.00001,
                    third: 1 / 3,
                    whole: 120.0,
                    big: 123456789012345678901234567890,
                    neg: -0.125,
                    d: 0.1 + 0.2,
                    f: 2 ** 0.5,
                    members: Set([1, 2, "x"]),
                    status: Status.Shipped,
                    text: "quote \" slash \\ tab \t newline \n é 😀 <tag> & 'apos'",
                    "key with \"quotes\"": [nil, true, false],
                    nested: [{ a: 1 }, { a: 1 }, { a: "a" }],
                }
                print(Json.stringify(data))
                print(Json.parse("{\"k\\u00e9y\": \"v\\u00e9\", \"\\n\": [\"a\", \"a\", \"a\"], \"é\": \"😀\"}"))
                print(Json.stringify(Json.parse("[1.50, 1e2, 1E-7, -0, 0.0, 12345678901234567890123]")))
                """
            )
        );
    }
}
