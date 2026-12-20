namespace Smolt.Tests;

/// <summary>
/// The standard library: string methods, conversions, list methods, sets, maps,
/// Random, File and input().
/// </summary>
public class StandardLibraryTests
{
    private static string[] Run(string source, string? input = null)
    {
        RunResult result = SmoltRunner.RunOnce(source, input);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    /// <summary>Prints one expression and returns what it printed.</summary>
    private static string Print(string expression) => Assert.Single(Run($"print({expression});"));

    private static string Error(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.True(result.HasRuntimeError, "expected a runtime error");
        return result.Errors;
    }

    // ---- Strings ----

    [Theory]
    [InlineData("\"hello\".length", "5")]
    [InlineData("\"\".length", "0")]
    [InlineData("\"Hello\".upper()", "HELLO")]
    [InlineData("\"Hello\".lower()", "hello")]
    [InlineData("\"  hi  \".trim() + \"!\"", "hi!")]
    [InlineData("\"hello\".contains(\"ell\")", "true")]
    [InlineData("\"hello\".contains(\"z\")", "false")]
    [InlineData("\"hello\".startsWith(\"he\")", "true")]
    [InlineData("\"hello\".endsWith(\"lo\")", "true")]
    [InlineData("\"hello\".indexOf(\"l\")", "2")]
    [InlineData("\"hello\".indexOf(\"z\")", "-1")]
    [InlineData("\"hello\".substring(1)", "ello")]
    [InlineData("\"hello\".substring(1, 3)", "el")]
    [InlineData("\"a,b,,c\".split(\",\")", "[\"a\", \"b\", \"\", \"c\"]")]
    [InlineData("\"abc\".chars()", "[\"a\", \"b\", \"c\"]")]
    [InlineData("\"a-b-c\".replace(\"-\", \"+\")", "a+b+c")]
    [InlineData("\"ab\".repeat(3)", "ababab")]
    [InlineData("\"hello\"[1]", "e")]
    [InlineData("\"hello\".upper().length", "5")]
    public void String_methods(string expression, string expected)
    {
        Assert.Equal(expected, Print(expression));
    }

    [Fact]
    public void Strings_support_escapes()
    {
        Assert.Equal(
            ["say \"hi\"", "a\\b", "x", "y", "tab\there"],
            Run(
                @"print(""say \""hi\"""") ; print(""a\\b""); print(""x\ny""); print(""tab\there"");"
            )
        );
    }

    [Fact]
    public void Escaped_quote_does_not_end_a_string()
    {
        Assert.Equal(["5"], Run(@"print(""a\""bc"".length + 1);"));
    }

    [Fact]
    public void Unknown_escape_is_a_syntax_error()
    {
        RunResult result = SmoltRunner.RunOnce(@"print(""a\qb"");");
        Assert.True(result.HasError);
        Assert.Contains("Unknown escape sequence", result.Errors);
    }

    [Fact]
    public void String_methods_work_on_variables()
    {
        Assert.Equal(["HI"], Run("let s = \"hi\"; print(s.upper());"));
    }

    [Theory]
    [InlineData("\"abc\".substring(2, 9)", "c")]
    [InlineData("\"hello\".substring(-3)", "llo")]
    [InlineData("\"hello\".substring(1, -1)", "ell")]
    [InlineData("\"hello\".substring(4, 2) + \"|\"", "|")]
    [InlineData("\"hello\".substring(-99, 2)", "he")]
    [InlineData("\"abc\"[-1]", "c")]
    [InlineData("\"abc\"[-3]", "a")]
    [InlineData("[1, 2, 3, 4].slice(-2)", "[3, 4]")]
    [InlineData("[1, 2, 3].slice(0, 10)", "[1, 2, 3]")]
    [InlineData("[1, 2, 3].slice(5)", "[]")]
    [InlineData("[1, 2, 3].slice(2, 1)", "[]")]
    [InlineData("[1, 2, 3].slice(0, -1)", "[1, 2]")]
    [InlineData("[1, 2, 3].slice()", "[1, 2, 3]")]
    [InlineData("[1, 2, 3][-1]", "3")]
    [InlineData("[1, 2, 3].at(-3)", "1")]
    public void Slices_clamp_and_negative_positions_count_from_the_end(
        string expression,
        string expected
    )
    {
        Assert.Equal(expected, Print(expression));
    }

    [Fact]
    public void A_slice_is_a_copy()
    {
        Assert.Equal(
            ["[1, 2]", "[1, 2, 3]"],
            Run("let a = [1, 2]; let b = a.slice(); b.add(3); print(a); print(b);")
        );
    }

    [Fact]
    public void Negative_indexes_write_and_remove_from_the_end()
    {
        Assert.Equal(
            ["[1, 9]", "9", "[1]"],
            Run("let a = [1, 2]; a[-1] = 9; print(a); print(a.remove(-1)); print(a);")
        );
    }

    [Theory]
    [InlineData("[1, 2][-3]")]
    [InlineData("\"abc\"[-4]")]
    [InlineData("[1, 2].slice(0.5)")]
    public void An_index_past_the_start_is_still_an_error(string expression)
    {
        Assert.Contains(
            expression.Contains("slice") ? "whole number" : "out of range",
            Error($"print({expression});")
        );
    }

    [Fact]
    public void String_index_out_of_range_is_a_runtime_error()
    {
        Assert.Contains("out of range", Error("print(\"abc\"[3]);"));
    }

    [Fact]
    public void Strings_cannot_be_changed_through_an_index()
    {
        Assert.Contains("Strings can't be changed", Error("let s = \"abc\"; s[0] = \"x\";"));
    }

    [Fact]
    public void Unknown_string_method_is_a_runtime_error()
    {
        Assert.Contains("String has no 'nope'.", Error("\"abc\".nope();"));
    }

    [Fact]
    public void Wrong_argument_count_for_a_method_with_optional_arguments()
    {
        Assert.Contains(
            "Expected 1 or 2 arguments but got 3.",
            Error("\"abc\".substring(1, 2, 3);")
        );
    }

    // ---- Conversions ----

    [Theory]
    [InlineData("str(12.5)", "12.5")]
    [InlineData("str([1, \"a\"]) + \"!\"", "[1, \"a\"]!")]
    [InlineData("str(nil)", "nil")]
    [InlineData("num(\"42\") + 1", "43")]
    [InlineData("num(\" 2.5 \")", "2.5")]
    [InlineData("num(\"abc\")", "nil")]
    [InlineData("num(7)", "7")]
    [InlineData("type(1)", "number")]
    [InlineData("type(\"a\")", "string")]
    [InlineData("type(true)", "boolean")]
    [InlineData("type(nil)", "nil")]
    [InlineData("type([1])", "list")]
    [InlineData("type(Set())", "set")]
    [InlineData("type(Map())", "map")]
    [InlineData("type(clock)", "function")]
    [InlineData("type((x) => x)", "function")]
    [InlineData("type(Math)", "module")]
    [InlineData("type(Random)", "module")]
    public void Conversions_and_type(string expression, string expected)
    {
        Assert.Equal(expected, Print(expression));
    }

    [Fact]
    public void Type_of_classes_and_instances()
    {
        Assert.Equal(["class", "instance"], Run("class A {} print(type(A)); print(type(A()));"));
    }

    // ---- Numbers and padding ----

    [Theory]
    [InlineData("3.14159.fixed(2)", "3.14")]
    [InlineData("2.fixed(1)", "2.0")]
    [InlineData("2.5.fixed(0)", "3")]
    [InlineData("1234.5678.fixed(3)", "1234.568")]
    [InlineData("2.5.round()", "3")]
    [InlineData("(-2.5).round()", "-3")]
    [InlineData("3.14159.round(2)", "3.14")]
    [InlineData("2.7.floor()", "2")]
    [InlineData("2.1.ceiling()", "3")]
    [InlineData("(-4).abs()", "4")]
    [InlineData("4.isWhole()", "true")]
    [InlineData("4.5.isWhole()", "false")]
    [InlineData("\"7\".padStart(3, \"0\")", "007")]
    [InlineData("\"ab\".padEnd(5, \".\") + \"|\"", "ab...|")]
    [InlineData("\"ab\".padStart(4) + \"|\"", "  ab|")]
    [InlineData("\"abc\".padStart(5, \"xy\")", "xyabc")]
    [InlineData("\"long\".padEnd(2)", "long")]
    public void Numbers_format_and_strings_pad(string expression, string expected)
    {
        Assert.Equal(expected, Print(expression));
    }

    [Theory]
    [InlineData("1.fixed(16)", "from 0 to 15")]
    [InlineData("1.fixed(1.5)", "must be a whole number")]
    [InlineData("\"a\".padStart(3, \"\")", "The fill can't be empty.")]
    [InlineData("1.nope()", "Number has no 'nope'.")]
    public void Bad_number_and_padding_arguments_are_errors(string expression, string message)
    {
        Assert.Contains(message, Error($"print({expression});"));
    }

    // ---- Lists ----

    [Theory]
    [InlineData("[1, 2, 3].map((x) => x * 2)", "[2, 4, 6]")]
    [InlineData("[1, 2, 3, 4].filter((x) => x % 2 == 0)", "[2, 4]")]
    [InlineData("[1, 2, 3].reduce((a, b) => a + b, 10)", "16")]
    [InlineData("[1, 2, 3].reduce((a, b) => a * b)", "6")]
    [InlineData("[3, 1, 2].sort()", "[1, 2, 3]")]
    [InlineData("[\"b\", \"a\"].sort()", "[\"a\", \"b\"]")]
    [InlineData("[1, 3, 2].sort((a, b) => b - a)", "[3, 2, 1]")]
    [InlineData("[1, 2].contains(2)", "true")]
    [InlineData("[1, [2]].contains([2])", "true")]
    [InlineData("[1, 2].contains(3)", "false")]
    [InlineData("[5, 6, 7].indexOf(7)", "2")]
    [InlineData("[5].indexOf(1)", "-1")]
    [InlineData("[1, 2, 3, 4].slice(1)", "[2, 3, 4]")]
    [InlineData("[1, 2, 3, 4].slice(1, 3)", "[2, 3]")]
    [InlineData("[1, 2, 3].join()", "123")]
    [InlineData("[1, \"a\", nil].join(\", \")", "1, a, nil")]
    [InlineData("[1, 2, 3].reverse()", "[3, 2, 1]")]
    [InlineData("[].isEmpty()", "true")]
    [InlineData("[1, 2, 3].any((x) => x > 2)", "true")]
    [InlineData("[1, 2, 3].all((x) => x > 2)", "false")]
    [InlineData("[1, 2, 3].find((x) => x > 1)", "2")]
    [InlineData("[1, 2, 3].find((x) => x > 5)", "nil")]
    public void List_methods(string expression, string expected)
    {
        Assert.Equal(expected, Print(expression));
    }

    [Fact]
    public void Sort_and_reverse_change_the_list()
    {
        Assert.Equal(
            ["[1, 2, 3]", "[3, 2, 1]"],
            Run("let a = [2, 3, 1]; a.sort(); print(a); a.reverse(); print(a);")
        );
    }

    [Fact]
    public void Sort_is_stable()
    {
        Assert.Equal(
            ["[\"a1\", \"b1\", \"b2\", \"a2\"]"],
            Run("print([\"b2\", \"a1\", \"b1\", \"a2\"].sort((x, y) => num(x[1]) - num(y[1])));")
        );
    }

    [Fact]
    public void Insert_and_clear()
    {
        Assert.Equal(
            ["[0, 1, 2, 3, 4]", "[]"],
            Run(
                "let a = [1, 3]; a.insert(0, 0); a.insert(2, 2); a.insert(4, 4); print(a); a.clear(); print(a);"
            )
        );
    }

    [Fact]
    public void For_each_calls_the_function_for_each_item()
    {
        Assert.Equal(["a", "b"], Run("[\"a\", \"b\"].forEach((x) => { print(x); });"));
    }

    [Fact]
    public void Map_does_not_change_the_list()
    {
        Assert.Equal(["[1, 2]"], Run("let a = [1, 2]; a.map((x) => x + 1); print(a);"));
    }

    [Fact]
    public void Callback_with_the_wrong_number_of_parameters_is_a_runtime_error()
    {
        Assert.Contains("must take 1 parameter", Error("[1].map((a, b) => a);"));
    }

    [Theory]
    [InlineData("[1, 2].map((x, y = 10) => x + y)", "[11, 12]")]
    [InlineData("[1, 2].map((...xs) => xs)", "[[1], [2]]")]
    [InlineData("[1, 2].map(Box)", "[Box(v: 1), Box(v: 2)]")]
    [InlineData("[1, 2].map(double)", "[2, 4]")]
    [InlineData("[1, 2].map(str)", "[\"1\", \"2\"]")]
    [InlineData("[1, 2].map(b.add)", "[101, 102]")]
    [InlineData("[3, 1, 2].reduce((a, x) => a + x, 0)", "6")]
    [InlineData("[3, 1, 2].reduce((a, x, z = 1) => a + x * z, 0)", "6")]
    [InlineData("[1, 2].map((x) => [x, x].map((y) => y * x))", "[[1, 1], [4, 4]]")]
    public void Callbacks_take_every_kind_of_function(string expression, string expected)
    {
        string source = $$"""
            data class Box(v)
            fun double(x) { return x * 2; }
            class Adder { init(n) { self.n = n; } add(x) { return x + self.n; } }
            let b = Adder(100);
            print({{expression}});
            """;
        Assert.Equal(expected, Assert.Single(Run(source)));
    }

    [Fact]
    public void A_callback_with_a_hinted_parameter_checks_it()
    {
        Assert.Contains("was given a string", Error("[\"a\"].map((x: number) => x);"));
    }

    [Fact]
    public void A_callback_calling_its_own_method_runs_out_of_stack_cleanly()
    {
        Assert.Contains("Stack overflow.", Error("fun f(x) { return [x].map(f); }\nf(1);"));
    }

    [Fact]
    public void Callback_that_is_not_a_function_is_a_runtime_error()
    {
        Assert.Contains("map expects a function", Error("[1].map(5);"));
    }

    [Fact]
    public void Error_inside_a_callback_reports_its_own_line()
    {
        string errors = Error("let a = [1];\na.map((x) => {\n  return x + nil;\n});");
        Assert.Contains("[line 3]", errors);
    }

    [Fact]
    public void Sorting_mixed_values_is_a_runtime_error()
    {
        Assert.Contains("Cannot apply operator '<'", Error("[1, \"a\"].sort();"));
    }

    [Fact]
    public void Reduce_of_an_empty_list_without_a_start_is_a_runtime_error()
    {
        Assert.Contains("empty list", Error("[].reduce((a, b) => a + b);"));
    }

    // ---- Sets ----

    [Theory]
    [InlineData("Set()", "Set {}")]
    [InlineData("Set([3, 1, 3, 2])", "Set {3, 1, 2}")]
    [InlineData("Set([\"a\"])", "Set {\"a\"}")]
    [InlineData("Set([1, 2]).count", "2")]
    [InlineData("Set([1, 2]).contains(2)", "true")]
    [InlineData("Set([1, 2]).union(Set([2, 3]))", "Set {1, 2, 3}")]
    [InlineData("Set([1, 2]).union([3])", "Set {1, 2, 3}")]
    [InlineData("Set([1, 2, 3]).intersect(Set([2, 3, 4]))", "Set {2, 3}")]
    [InlineData("Set([1, 2, 3]).difference(Set([2]))", "Set {1, 3}")]
    [InlineData("Set([1, 2]).symmetricDifference(Set([2, 3]))", "Set {1, 3}")]
    [InlineData("Set([1]).isSubsetOf(Set([1, 2]))", "true")]
    [InlineData("Set([1, 3]).isSubsetOf(Set([1, 2]))", "false")]
    [InlineData("Set([1, 2]).isSupersetOf(Set([2]))", "true")]
    [InlineData("Set([1]).isDisjointFrom(Set([2]))", "true")]
    [InlineData("Set([1, 2]) + Set([3])", "Set {1, 2, 3}")]
    [InlineData("Set([1, 2]) - Set([1])", "Set {2}")]
    [InlineData("Set([1, 2]) == Set([2, 1])", "true")]
    [InlineData("Set([1]) == Set([2])", "false")]
    [InlineData("Set([2, 1]).toList()", "[2, 1]")]
    [InlineData("Set([[1, 2], [1, 2]]).count", "1")]
    [InlineData("Set([0, -0]).count", "1")]
    [InlineData("Set(\"hello\".chars()).count", "4")]
    [InlineData("Set().isEmpty()", "true")]
    public void Set_operations(string expression, string expected)
    {
        Assert.Equal(expected, Print(expression));
    }

    [Fact]
    public void Add_and_remove_report_whether_the_set_changed()
    {
        Assert.Equal(
            ["true", "false", "true", "false", "Set {}"],
            Run(
                "let s = Set(); print(s.add(1)); print(s.add(1)); print(s.remove(1)); print(s.remove(1)); print(s);"
            )
        );
    }

    [Fact]
    public void Set_operations_return_new_sets()
    {
        Assert.Equal(["Set {1}"], Run("let a = Set([1]); a.union(Set([2])); print(a);"));
    }

    [Fact]
    public void For_each_over_a_set()
    {
        Assert.Equal(["1", "2"], Run("Set([1, 2]).forEach((x) => { print(x); });"));
    }

    // ---- Maps ----

    [Fact]
    public void Map_reads_and_writes_with_indexes()
    {
        Assert.Equal(
            ["1", "nil", "Map {\"a\": 1, \"b\": 2}", "2"],
            Run(
                "let m = Map(); m[\"a\"] = 1; m[\"b\"] = 2; print(m[\"a\"]); print(m[\"z\"]); print(m); print(m.count);"
            )
        );
    }

    [Fact]
    public void Map_methods()
    {
        string[] output = Run(
            """
            let m = Map();
            m.set("x", 10);
            m.set(1, "one");
            print(m.get("x"));
            print(m.get("y", 0));
            print(m.get("y"));
            print(m.has(1));
            print(m.keys());
            print(m.values());
            print(m.entries());
            print(m.remove("x"));
            print(m.remove("x"));
            print(m);
            m.clear();
            print(m.isEmpty());
            """
        );

        Assert.Equal(
            [
                "10",
                "0",
                "nil",
                "true",
                "[\"x\", 1]",
                "[10, \"one\"]",
                "[[\"x\", 10], [1, \"one\"]]",
                "10",
                "nil",
                "Map {1: \"one\"}",
                "true",
            ],
            output
        );
    }

    [Fact]
    public void Map_items_can_be_incremented()
    {
        Assert.Equal(
            ["2"],
            Run("let m = Map(); m[\"n\"] = 0; m[\"n\"]++; ++m[\"n\"]; print(m[\"n\"]);")
        );
    }

    [Fact]
    public void Map_from_pairs_and_for_each()
    {
        Assert.Equal(
            ["a=1", "b=2"],
            Run("Map([[\"a\", 1], [\"b\", 2]]).forEach((k, v) => { print(k + \"=\" + v); });")
        );
    }

    [Fact]
    public void Counting_words_with_a_map()
    {
        Assert.Equal(
            ["Map {\"a\": 2, \"b\": 1}"],
            Run(
                "let counts = Map(); \"a b a\".split(\" \").forEach((w) => { counts[w] = counts.get(w, 0) + 1; }); print(counts);"
            )
        );
    }

    [Fact]
    public void Maps_compare_by_contents()
    {
        Assert.Equal(
            ["true", "false"],
            Run("print(Map([[1, 2]]) == Map([[1, 2]])); print(Map([[1, 2]]) == Map([[1, 3]]));")
        );
    }

    [Fact]
    public void Map_from_something_other_than_pairs_is_a_runtime_error()
    {
        Assert.Contains("[key, value]", Error("Map([1, 2]);"));
    }

    [Fact]
    public void Indexing_a_number_is_a_runtime_error()
    {
        Assert.Contains(
            "Only lists, maps and strings can be indexed.",
            Error("let n = 1; print(n[0]);")
        );
    }

    // ---- Random ----

    [Fact]
    public void Random_is_repeatable_with_a_seed()
    {
        string[] output = Run(
            """
            Random.seed(42);
            let a = [Random.next(), Random.between(1, 6), Random.choice(["x", "y", "z"])];
            Random.seed(42);
            let b = [Random.next(), Random.between(1, 6), Random.choice(["x", "y", "z"])];
            print(a == b);
            """
        );

        Assert.Equal(["true"], output);
    }

    [Fact]
    public void Random_values_are_in_range()
    {
        string[] output = Run(
            """
            let ok = true;
            for (let i = 0; i < 200; i++) {
              let n = Random.next();
              let d = Random.between(1, 6);
              if (n < 0 or n >= 1 or d < 1 or d > 6 or d != Math.floor(d)) ok = false;
            }
            print(ok);
            """
        );

        Assert.Equal(["true"], output);
    }

    [Fact]
    public void Shuffle_keeps_the_items()
    {
        Assert.Equal(
            ["[1, 2, 3, 4, 5]"],
            Run("let a = [1, 2, 3, 4, 5]; Random.shuffle(a); print(a.sort());")
        );
    }

    [Fact]
    public void Choice_from_an_empty_list_is_a_runtime_error()
    {
        Assert.Contains("empty list", Error("Random.choice([]);"));
    }

    // ---- Files ----

    [Fact]
    public void Files_can_be_written_and_read()
    {
        string folder = Path.Combine(
            AppContext.BaseDirectory,
            "file-tests",
            Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "notes.txt").Replace("\\", "/");

        try
        {
            string[] output = Run(
                $$"""
                let path = "{{path}}";
                print(File.exists(path));
                File.write(path, "one\ntwo");
                File.append(path, "\nthree");
                print(File.exists(path));
                print(File.read(path).length);
                print(File.lines(path));
                """
            );

            Assert.Equal(["false", "true", "13", "[\"one\", \"two\", \"three\"]"], output);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Reading_a_missing_file_is_a_runtime_error()
    {
        Assert.Contains("Can't read", Error("File.read(\"no/such/file.txt\");"));
    }

    // ---- Input ----

    [Fact]
    public void Input_reads_lines()
    {
        Assert.Equal(
            ["Name? Hello, Ada", "nil"],
            Run("let name = input(\"Name? \"); print(\"Hello, \" + name); print(input());", "Ada\n")
        );
    }

    [Fact]
    public void Input_without_a_prompt()
    {
        Assert.Equal(["3"], Run("print(num(input()) + num(input()));", "1\n2\n"));
    }
}
