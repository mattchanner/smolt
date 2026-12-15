using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>
/// Exponent literals, raw strings, the Error a catch receives, string slice and format, sort by
/// a key, the length property, destructuring assignment and the wording of type errors.
/// </summary>
public class ReviewReadinessTests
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

    [Theory]
    [InlineData("1e3", "1000")]
    [InlineData("2.5e-3", "0.0025")]
    [InlineData("1E-05", "1E-05")]
    [InlineData("6.02E+23", "602000000000000000000000")]
    [InlineData("1e300 * 10", "1E+301")]
    [InlineData("0.1e1 + 0.2e1", "3")]
    public void Numbers_can_have_an_exponent(string expression, string expected)
    {
        Assert.Equal([expected], Output($"print({expression})"));
    }

    [Fact]
    public void A_number_printed_with_an_exponent_reads_back_the_same()
    {
        Assert.Equal(["true"], Output("print(1E-05 == 0.00001)"));
    }

    [Fact]
    public void An_e_without_digits_after_it_is_not_an_exponent()
    {
        Assert.Contains("Expect", Error("let e = 1\nprint(2e)"));
    }

    [Fact]
    public void A_number_too_big_for_a_double_is_a_syntax_error()
    {
        Assert.Contains("The number is too big.", Error("print(1e400)"));
    }

    [Theory]
    [InlineData("r\"a\\d+\"", "a\\d+")]
    [InlineData("r\"C:\\temp\\new\"", "C:\\temp\\new")]
    [InlineData("r\"${x}\"", "${x}")]
    [InlineData("r\"\" + \"|\"", "|")]
    public void Raw_strings_take_their_text_as_written(string literal, string expected)
    {
        Assert.Equal([expected], Output($"print({literal})"));
    }

    [Fact]
    public void Raw_strings_suit_regular_expressions()
    {
        Assert.Equal(["42"], Output("print(Regex.find(r\"\\d+\", \"answer: 42\").value)"));
    }

    [Fact]
    public void A_raw_string_may_span_lines_and_r_is_still_a_name()
    {
        Assert.Equal(["a", "b", "5"], Output("print(r\"a\nb\")\nlet r = 5\nprint(r)"));
    }

    [Fact]
    public void An_unterminated_raw_string_is_a_syntax_error()
    {
        Assert.Contains("Unterminated string.", Error("print(r\"abc)"));
    }

    [Fact]
    public void A_catch_receives_an_Error_for_the_interpreters_own_errors()
    {
        Assert.Equal(
            [
                "error",
                "List index 5 is out of range (count 1).",
                "index",
                "1",
                "22",
                "[\"f (line 1)\"]",
                "true",
                "oops: List index 5 is out of range (count 1).",
            ],
            Output(
                """
                fun f(xs) { return xs[5] }
                try { f([1]) } catch (e) {
                    print(type(e))
                    print(e.message)
                    print(e.kind)
                    print(e.line)
                    print(e.column)
                    print(e.stack)
                    print(e is Error)
                    print("oops: ${e}")
                }
                """
            )
        );
    }

    [Theory]
    [InlineData("nil.x", "member")]
    [InlineData("undefinedName", "name")]
    [InlineData("\"a\" * 2", "type")]
    [InlineData("5()", "type")]
    [InlineData("[1][3]", "index")]
    [InlineData("\"abc\".substring(1, 2, 3)", "arguments")]
    [InlineData("assert(false)", "assertion")]
    [InlineData("Json.parse(\"{\")", "module")]
    public void Each_error_has_a_kind(string code, string kind)
    {
        Assert.Equal([kind], Output($"try {{ {code} }} catch (e) {{ print(e.kind) }}"));
    }

    [Fact]
    public void A_script_can_throw_an_Error_of_its_own()
    {
        Assert.Equal(
            ["validation", "too long", "2", "error"],
            Output(
                """
                try {
                    throw Error("too long", "validation")
                } catch (e) {
                    print(e.kind)
                    print(e.message)
                    print(e.line)
                    print(Error("x").kind)
                }
                """
            )
        );
    }

    [Fact]
    public void An_uncaught_Error_reports_its_message()
    {
        RunResult result = SmoltRunner.RunOnce("throw Error(\"boom\")");
        Assert.True(result.HasRuntimeError);
        Assert.Contains("boom", result.Errors);
    }

    [Fact]
    public void Rethrowing_an_Error_keeps_where_it_first_happened()
    {
        Assert.Equal(
            ["2"],
            Output(
                """
                try {
                    try { [][1] } catch (e) {
                        throw e
                    }
                } catch (e) { print(e.line) }
                """
            )
        );
    }

    [Fact]
    public void Thrown_values_that_are_not_Errors_arrive_unchanged()
    {
        Assert.Equal(
            ["string", "plain"],
            Output("try { throw \"plain\" } catch (e) {\n    print(type(e))\n    print(e)\n}")
        );
    }

    [Fact]
    public void The_editor_completes_the_members_of_a_caught_error()
    {
        string source = "try { x() } catch (e) {\n    e.\n}";
        LanguageService service = LanguageService.Create(source);
        string[] labels = [.. service.GetCompletions(2, 7).Items.Select(i => i.Label)];
        Assert.Contains("message", labels);
        Assert.Contains("kind", labels);
        Assert.Contains("line", labels);
    }

    [Theory]
    [InlineData("\"hello\".slice(1, 3)", "el")]
    [InlineData("\"hello\".slice(-3)", "llo")]
    [InlineData("\"hello\".slice()", "hello")]
    [InlineData("\"hello\".slice(10) + \"|\"", "|")]
    public void Strings_slice_as_lists_do(string expression, string expected)
    {
        Assert.Equal([expected], Output($"print({expression})"));
    }

    [Theory]
    [InlineData("\"{} and {}\".format(1, 2)", "1 and 2")]
    [InlineData("\"{1} {0} {1}\".format(\"a\", \"b\")", "b a b")]
    [InlineData("\"{name} is {age}\".format({ name: \"Ada\", age: 36 })", "Ada is 36")]
    [InlineData("\"{{{}}}\".format(5)", "{5}")]
    [InlineData("\"{0:N2}\".format(1234.5)", "1,234.50")]
    [InlineData("\"{0:0.000}\".format(1 / 3)", "0.333")]
    [InlineData("\"{0:X}\".format(255)", "FF")]
    [InlineData("\"[{0,5}]\".format(\"ab\")", "[   ab]")]
    [InlineData("\"[{0,-5}]\".format(\"ab\")", "[ab   ]")]
    [InlineData("\"[{0,8:0.0}]\".format(2.25)", "[     2.3]")]
    [InlineData("\"{0:yyyy-MM-dd}\".format(Date.of(2024, 3, 9))", "2024-03-09")]
    [InlineData("\"{} {}\".format([1, 2], nil)", "[1, 2] nil")]
    public void Format_fills_in_values(string expression, string expected)
    {
        Assert.Equal([expected], Output($"print({expression})"));
    }

    [Theory]
    [InlineData("\"{2}\".format(1)", "The format asks for value 2, but only 1 was given (0 to 0).")]
    [InlineData("\"{}\".format()", "The format asks for value 0, but no values were given.")]
    [InlineData("\"{a\".format(1)", "A '{' has no '}' to close it; write '{{' for a brace.")]
    [InlineData("\"a}\".format(1)", "A '}' must close a '{', or be doubled as '}}' for a brace.")]
    [InlineData(
        "\"{0:N2}\".format(\"x\")",
        "The format ':N2' needs a number or a date, not a string."
    )]
    [InlineData("\"{name}\".format(1)", "{name} names a key, so give one map to format")]
    public void Format_explains_what_is_wrong(string expression, string message)
    {
        Assert.Contains(message, Error($"print({expression})"));
    }

    [Theory]
    [InlineData("[\"b\", \"a\", \"C\"].sort()", "[\"C\", \"a\", \"b\"]")]
    [InlineData("[\"b\", \"a\", \"C\"].sort(w => w.lower())", "[\"a\", \"b\", \"C\"]")]
    [InlineData("[3, 1, 2].sort((a, b) => b - a)", "[3, 2, 1]")]
    [InlineData("[\"ccc\", \"a\", \"bb\"].sort(w => w.length)", "[\"a\", \"bb\", \"ccc\"]")]
    [InlineData(
        "[[2, \"x\"], [1, \"y\"], [2, \"a\"]].sort(p => p[0])",
        "[[1, \"y\"], [2, \"x\"], [2, \"a\"]]"
    )]
    public void Sort_takes_a_key_or_a_comparison(string expression, string expected)
    {
        Assert.Equal([expected], Output($"print({expression})"));
    }

    [Fact]
    public void A_sort_key_is_worked_out_once_per_item()
    {
        Assert.Equal(
            ["3"],
            Output(
                """
                let calls = 0
                [3, 1, 2].sort(x => { calls++; return x })
                print(calls)
                """
            )
        );
    }

    [Fact]
    public void Length_is_a_property()
    {
        Assert.Equal(["5", "0"], Output("print(\"hello\".length)\nprint(\"\".length)"));
    }

    [Fact]
    public void Count_is_a_property_of_lists_sets_and_maps()
    {
        Assert.Equal(
            ["3", "2", "1", "0"],
            Output(
                "print([1, 2, 3].count)\nprint(Set([1, 2]).count)\nprint({ a: 1 }.count)\nprint([].count)"
            )
        );
    }

    [Theory]
    [InlineData("[1].count()")]
    [InlineData("Set([1]).count()")]
    [InlineData("{ a: 1 }.count()")]
    public void Calling_count_says_to_leave_out_the_brackets(string expression)
    {
        Assert.Contains(
            "'count' is a property, not a method: leave out the (), as in .count.",
            Error($"print({expression})")
        );
    }

    [Fact]
    public void A_map_key_named_count_is_read_with_brackets()
    {
        Assert.Equal(
            ["1", "7"],
            Output("let m = { \"count\": 7 }\nprint(m.count)\nprint(m[\"count\"])")
        );
    }

    [Fact]
    public void Calling_length_says_to_leave_out_the_brackets()
    {
        Assert.Contains(
            "'length' is a property, not a method: leave out the (), as in .length.",
            Error("print(\"abc\".length())")
        );
    }

    [Fact]
    public void The_editor_offers_length_as_a_property()
    {
        LanguageService service = LanguageService.Create("let s = \"abc\"\ns.");
        CompletionItem length = Assert.Single(service.GetCompletions(2, 3).Items, i =>
            i.Label == "length"
        );
        Assert.Null(length.InsertText);
    }

    [Fact]
    public void A_list_can_be_unpacked_into_existing_variables()
    {
        Assert.Equal(
            ["2 1", "[5, 0] Map {\"k\": 6}", "1 [2, 3]", "1 2 3"],
            Output(
                """
                let a = 1
                let b = 2
                [a, b] = [b, a]
                print(a, b)
                let xs = [0, 0]
                let m = {}
                [xs[0], m.k, _] = [5, 6, 7]
                print(xs, m)
                let first
                let rest
                [first, ...rest] = [1, 2, 3]
                print(first, rest)
                let c
                let d
                [[c, d], a] = [[1, 2], 3]
                print(c, d, a)
                """
            )
        );
    }

    [Fact]
    public void Fields_can_be_unpacked_into()
    {
        Assert.Equal(
            ["3 4"],
            Output(
                """
                class P {
                    init(pair) { [self.x, self.y] = pair }
                }
                let p = P([3, 4])
                print(p.x, p.y)
                """
            )
        );
    }

    [Theory]
    [InlineData("let a\nlet b\n[a, b] = [1]", "Expected a list of 2 to unpack but got 1.")]
    [InlineData(
        "let a\nlet b\n[a, ...b] = []",
        "Expected a list of at least 1 to unpack but got 0."
    )]
    [InlineData("let a\n[a] = 5", "Expected a list to unpack but got a number.")]
    [InlineData(
        "const k = 1\nlet z\n[k, z] = [1, 2]",
        "'k' is a constant, so it can't be assigned."
    )]
    [InlineData(
        "let a\n[a, 1] = [1, 2]",
        "Each target in [...] = must be a name, a field, an index or a [...] of targets."
    )]
    [InlineData("let a\nlet b\n[...a, b] = [1, 2]", "A '...' target must be the last one.")]
    public void Unpacking_explains_what_is_wrong(string source, string message)
    {
        Assert.Contains(message, Error(source));
    }

    [Theory]
    [InlineData("nil.x", "Can't read 'x' of nil.")]
    [InlineData("true.x", "Can't read 'x' of a boolean.")]
    [InlineData(
        "let b = true\nb.x = 1",
        "Can't set 'x' on a boolean: only instances and maps have fields."
    )]
    [InlineData("\"ab\" * 3", "Cannot apply operator '*' to a string and a number.")]
    [InlineData("-\"a\"", "Cannot apply operator '-' to a string.")]
    [InlineData("[] < 1", "Cannot apply operator '<' to a list and a number.")]
    [InlineData(
        "class P {}\nP() + 1",
        "Cannot apply operator '+' to an instance of P and a number."
    )]
    [InlineData("5()", "Only functions and classes can be called, not a number.")]
    public void Type_errors_use_the_names_type_gives(string source, string message)
    {
        Assert.Contains(message, Error(source));
    }
}
