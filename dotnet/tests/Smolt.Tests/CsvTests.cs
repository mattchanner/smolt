namespace Smolt.Tests;

/// <summary>Csv.parse and Csv.stringify.</summary>
public class CsvTests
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
    public void Parse_makes_a_map_per_row_keyed_by_the_header()
    {
        Assert.Equal(
            ["[Map {\"sku\": \"A1\", \"qty\": \"2\"}, Map {\"sku\": \"B2\", \"qty\": \"10\"}]"],
            Output("""print(Csv.parse("sku,qty\nA1,2\nB2,10\n"))""")
        );
    }

    [Fact]
    public void Parse_without_a_header_gives_lists()
    {
        Assert.Equal(
            ["[[\"a\", \"b\"], [\"1\", \"\"]]"],
            Output("""print(Csv.parse("a,b\n1,\n", { header: false }))""")
        );
    }

    [Fact]
    public void Quoted_fields_hold_separators_quotes_and_line_breaks()
    {
        Assert.Equal(
            ["[\"Smith, Jo\", \"say \\\"hi\\\"\", \"two\\nlines\"]"],
            Output(
                """
                let rows = Csv.parse(
                    "\"Smith, Jo\",\"say \"\"hi\"\"\",\"two\nlines\"",
                    { header: false },
                )
                print(rows[0])
                """
            )
        );
    }

    [Fact]
    public void Line_breaks_may_be_crlf_and_blank_lines_are_skipped()
    {
        Assert.Equal(
            ["[[\"a\"], [\"b\"]]"],
            Output("""print(Csv.parse("a\r\n\r\nb\r\n", { header: false }))""")
        );
    }

    [Fact]
    public void Numbers_reads_fields_that_are_numbers()
    {
        Assert.Equal(
            ["12", "number", "A1", "string", "nil"],
            Output(
                """
                let rows = Csv.parse(
                    "sku,qty,note\nA1,12,\n",
                    { numbers: true },
                )
                print(rows[0].qty * 1)
                print(type(rows[0].qty))
                print(rows[0].sku)
                print(type(rows[0].sku))
                print(rows[0].note == "" ? nil : "?")
                """
            )
        );
    }

    [Fact]
    public void Another_separator()
    {
        Assert.Equal(
            ["[Map {\"a\": \"1,5\", \"b\": \"2\"}]"],
            Output("""print(Csv.parse("a;b\n1,5;2", { separator: ";" }))""")
        );
    }

    [Fact]
    public void A_short_row_leaves_the_rest_nil()
    {
        Assert.Equal(
            ["Map {\"a\": \"1\", \"b\": nil}"],
            Output("""print(Csv.parse("a,b\n1")[0])""")
        );
    }

    [Fact]
    public void A_long_row_is_an_error()
    {
        Assert.Contains(
            "Row 2 has 3 fields, but the header names 2.",
            Error("""Csv.parse("a,b\n1,2,3")""")
        );
    }

    [Fact]
    public void An_unclosed_quote_is_an_error()
    {
        Assert.Contains(
            "A quoted field starting before line 2 has no closing quote.",
            Error("Csv.parse(\"a\\n\\\"b\")")
        );
    }

    [Fact]
    public void An_unknown_option_is_an_error()
    {
        Assert.Contains(
            "Csv.parse has no option \"headers\". The options are header, separator, numbers.",
            Error("""Csv.parse("a", { headers: false })""")
        );
    }

    [Fact]
    public void A_bad_separator_is_an_error()
    {
        Assert.Contains(
            "The separator must be one character",
            Error("""Csv.parse("a", { separator: ";;" })""")
        );
    }

    [Fact]
    public void Stringify_writes_maps_with_a_header()
    {
        Assert.Equal(
            ["sku,qty,note", "A1,2,", "B2,10,\"big, heavy\""],
            Output(
                """
                print(Csv.stringify([
                    { sku: "A1", qty: 2 },
                    { sku: "B2", qty: 10, note: "big, heavy" },
                ]))
                """
            )
        );
    }

    [Fact]
    public void Stringify_writes_lists_as_they_are()
    {
        Assert.Equal(
            ["a;\"say \"\"hi\"\"\"", "1;"],
            Output("""print(Csv.stringify([["a", "say \"hi\""], [1, nil]], { separator: ";" }))""")
        );
    }

    [Fact]
    public void Stringify_can_leave_the_header_out()
    {
        Assert.Equal(
            ["1,2"],
            Output("""print(Csv.stringify([{ a: 1, b: 2 }], { header: false }))""")
        );
    }

    [Fact]
    public void Stringify_refuses_a_row_that_is_neither()
    {
        Assert.Contains(
            "Each row must be a list or a map, but row 2 is 5.",
            Error("""Csv.stringify([[1], 5])""")
        );
    }

    [Fact]
    public void What_stringify_writes_parse_reads_back()
    {
        Assert.Equal(
            ["true"],
            Output(
                """
                let rows = [
                    { name: "Jo, \"JJ\"", note: "one\ntwo" },
                    { name: "Ada", note: "" },
                ]
                print(Csv.parse(Csv.stringify(rows)) == rows)
                """
            )
        );
    }

    [Fact]
    public void Csv_is_safe_for_untrusted_scripts()
    {
        Assert.Contains("Csv", Smolt.Runtime.Builtins.Safe);
    }
}
