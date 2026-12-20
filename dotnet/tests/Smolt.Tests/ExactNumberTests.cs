using Smolt.Runtime;

namespace Smolt.Tests;

/// <summary>Numbers are exact decimals until something inexact, such as Math.sqrt or a .NET double, touches them.</summary>
public class ExactNumberTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.Equal("", result.Errors);
        return result.Output;
    }

    private static string Print(string expression) => Assert.Single(Run($"print({expression});"));

    private static SmoltLang Loaded(string source)
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.Run(source);
        Assert.False(smolt.HasError || smolt.HasRuntimeError, string.Join("\n", smolt.Diagnostics));
        return smolt;
    }

    [Theory]
    [InlineData("0.1 + 0.2", "0.3")]
    [InlineData("0.1 + 0.2 == 0.3", "true")]
    [InlineData("19.99 * 3", "59.97")]
    [InlineData("1.1 * 1.1", "1.21")]
    [InlineData("0.3 - 0.1", "0.2")]
    [InlineData("1 / 4", "0.25")]
    [InlineData("1 / 3", "0.3333333333333333333333333333")]
    [InlineData("10 / 2", "5")]
    [InlineData("5.5 % 2", "1.5")]
    [InlineData("-7 % 3", "-1")]
    [InlineData("1.1 ** 2", "1.21")]
    [InlineData("2 ** -2", "0.25")]
    [InlineData("10 ** 20", "100000000000000000000")]
    [InlineData("2.50", "2.5")]
    [InlineData("-0.5", "-0.5")]
    [InlineData("0.00001", "1E-05")]
    public void Arithmetic_on_numbers_written_in_a_script_is_exact(
        string expression,
        string expected
    ) => Assert.Equal(expected, Print(expression));

    [Theory]
    [InlineData("1 + 2", "3")]
    [InlineData("7 / 2", "3.5")]
    [InlineData("2 ** 10", "1024")]
    [InlineData("1.5 + 1.5", "3")]
    [InlineData("0 * -1", "0")]
    [InlineData("123456789", "123456789")]
    [InlineData("1000000000000000", "1000000000000000")]
    [InlineData("9007199254740993 + 1", "9007199254740994")]
    [InlineData("9007199254740991 + 1", "9007199254740992")]
    [InlineData("9007199254740992 - 1", "9007199254740991")]
    [InlineData("-9007199254740991 - 1", "-9007199254740992")]
    [InlineData("4503599627370496 * 2", "9007199254740992")]
    [InlineData("9007199254740993 / 3", "3002399751580331")]
    [InlineData("9007199254740993 % 10", "3")]
    [InlineData("1 / 0", "Infinity")]
    public void Whole_numbers_print_as_before(string expression, string expected) =>
        Assert.Equal(expected, Print(expression));

    [Fact]
    public void Adding_a_tenth_many_times_stays_exact()
    {
        Assert.Equal(
            ["100", "true"],
            Run(
                """
                let sum = 0
                for (let i = 0; i < 1000; i++) { sum += 0.1 }
                print(sum)
                print(sum == 100)
                """
            )
        );
    }

    [Theory]
    [InlineData("Math.sqrt(0.01) + 0.2", "0.30000000000000004")]
    [InlineData("Math.PI > 3.14", "true")]
    [InlineData("Math.sqrt(4) + 0.1 + 0.2", "2.3000000000000003")]
    public void Something_inexact_makes_a_double(string expression, string expected) =>
        Assert.Equal(expected, Print(expression));

    [Theory]
    [InlineData("1.5 * 79228162514264337593543950335", "1.188422437713965E+29")]
    [InlineData("1.5 ** 300", "6.720130653014567E+52")]
    [InlineData("0.00000000000001 * 0.00000000000001 * 0.0000001", "1E-35")]
    [InlineData("1 / 10 ** 20 / 10 ** 10 > 0", "true")]
    [InlineData("1 / 10 ** 20", "1E-20")]
    public void A_result_too_large_or_small_for_a_decimal_becomes_a_double(
        string expression,
        string expected
    ) => Assert.Equal(expected, Print(expression));

    [Theory]
    [InlineData("1e400", "Infinity")]
    [InlineData("1e3", "1000")]
    [InlineData("2.5e-3", "0.0025")]
    public void Exponent_text_is_read_like_other_numbers(string text, string expected) =>
        Assert.Equal(expected, Print($"num(\"{text}\")"));

    [Theory]
    [InlineData("Math.sqrt(4) == 2", "true")]
    [InlineData("Math.sqrt(0.25) == 0.5", "true")]
    [InlineData("Math.sqrt(4) < 2.5", "true")]
    [InlineData("Math.sqrt(4) >= 2", "true")]
    [InlineData("type(Math.sqrt(4))", "number")]
    [InlineData("type(0.1)", "number")]
    public void Exact_numbers_and_doubles_compare_by_value(string expression, string expected) =>
        Assert.Equal(expected, Print(expression));

    [Fact]
    public void Sets_and_maps_find_an_equal_number_in_either_form()
    {
        Assert.Equal(
            ["1", "true", "two", "true"],
            Run(
                """
                let s = Set([2])
                s.add(Math.sqrt(4))
                print(s.count)
                print(Math.sqrt(0.25) in Set([0.5]))
                let m = { [2]: "two" }
                print(m[Math.sqrt(4)])
                print(2.0 in Set([Math.sqrt(4)]))
                """
            )
        );
    }

    [Theory]
    [InlineData("2.345.round(2)", "2.35")]
    [InlineData("1.005.round(2)", "1.01")]
    [InlineData("2.5.round()", "3")]
    [InlineData("19.99.fixed(1)", "20.0")]
    [InlineData("1.005.fixed(2)", "1.01")]
    [InlineData("(1 / 3).fixed(4)", "0.3333")]
    [InlineData("Math.sqrt(2).fixed(3)", "1.414")]
    [InlineData("Math.sqrt(2).round(2)", "1.41")]
    [InlineData("(-2.5).floor()", "-3")]
    [InlineData("2.1.ceiling()", "3")]
    [InlineData("(-0.75).abs()", "0.75")]
    [InlineData("2.0.isWhole()", "true")]
    [InlineData("2.000000000000000000001.isWhole()", "false")]
    [InlineData("Math.sqrt(4).isWhole()", "true")]
    [InlineData("(0.1 + 0.2).isExact()", "true")]
    [InlineData("(2 ** 100).isExact()", "true")]
    [InlineData("(1 / 3).isExact()", "true")]
    [InlineData("Math.sqrt(4).isExact()", "false")]
    [InlineData("(Math.double(1) + 1).isExact()", "false")]
    [InlineData("(2 ** 100 / 3).isExact()", "false")]
    [InlineData("Math.abs(-0.1) + 0.2", "0.3")]
    [InlineData("Math.floor(2.75) + 0.1", "2.1")]
    [InlineData("Math.round(2.345, 2)", "2.34")]
    [InlineData("Math.max(0.1, 0.2) + 0.1", "0.3")]
    [InlineData("Math.min(Math.sqrt(4), 3)", "2")]
    public void Number_methods_work_on_both_forms(string expression, string expected) =>
        Assert.Equal(expected, Print(expression));

    [Fact]
    public void One_call_picks_the_overload_for_each_calls_numbers()
    {
        Assert.Equal(
            ["true", "false", "true", "false"],
            Run(
                """
                for (let x in [-0.1, Math.double(-0.1), -0.2, Math.sqrt(2)])
                    print(Math.abs(x).isExact())
                """
            )
        );
    }

    [Fact]
    public void Exact_steps_make_an_exact_range()
    {
        Assert.Equal(
            ["[0, 0.1, 0.2, 0.3, 0.4]", "true"],
            Run(
                """
                let steps = range(0, 0.5, 0.1)
                print(steps)
                print(steps[3] == 0.3)
                """
            )
        );
    }

    [Theory]
    [InlineData("[1, 2, 3][1.0]", "2")]
    [InlineData("[1, 2, 3][Math.sqrt(4)]", "3")]
    [InlineData("\"abc\"[2 / 2]", "b")]
    public void Whole_numbers_of_either_form_index_lists(string expression, string expected) =>
        Assert.Equal(expected, Print(expression));

    [Fact]
    public void An_index_that_is_nearly_whole_is_not_whole()
    {
        RunResult result = SmoltRunner.RunOnce("print([1, 2][1.0000000000000000001]);");

        Assert.Contains("out of range", result.Errors);
    }

    [Fact]
    public void Json_numbers_are_exact()
    {
        Assert.Equal(
            ["0.3", "{\"price\":19.99,\"total\":59.97,\"half\":2.5}"],
            Run(
                """
                let data = Json.parse("{\"a\": 0.1, \"b\": 0.2}")
                print(data["a"] + data["b"])
                print(Json.stringify({ price: 19.99, total: 19.99 * 3, half: 2.50 }))
                """
            )
        );
    }

    [Fact]
    public void Decimals_from_the_host_are_exact_both_ways()
    {
        SmoltLang smolt = Loaded("fun total(price, count) { return price * count }");
        smolt.SetGlobal("price", 19.99m);

        Assert.Equal(59.97m, smolt.Call("total", 19.99m, 3));
        Assert.Equal(59.97m, smolt.Call<decimal>("total", 19.99m, 3));
        Assert.Equal(true, smolt.Evaluate("price + 0.01 == 20"));
        Assert.Equal(0.3m, smolt.Evaluate("0.1 + 0.2"));
        Assert.Equal(
            79228162514264337593543950335m,
            smolt.Evaluate<decimal>("79228162514264337593543950335")
        );
    }

    [Fact]
    public void Doubles_from_the_host_stay_doubles()
    {
        SmoltLang smolt = Loaded("");
        smolt.SetGlobal("tenth", 0.1);
        smolt.SetGlobal("ratio", 0.5f);

        Assert.Equal(0.30000000000000004, smolt.Evaluate("tenth + 0.2"));
        Assert.Equal(0.75, smolt.Evaluate("ratio + 0.25"));
        Assert.Equal(0.30000000000000004m, smolt.Evaluate<decimal>("tenth + 0.2"));
    }

    [Fact]
    public void Whole_numbers_from_the_host_are_exact()
    {
        SmoltLang smolt = Loaded("");
        smolt.SetGlobal("count", 3);
        smolt.SetGlobal("big", long.MaxValue);

        Assert.Equal(0.3m, smolt.Evaluate("count * 0.1"));
        Assert.Equal(long.MaxValue, smolt.Evaluate<long>("big"));
        Assert.Equal(9007199254740993L, smolt.Evaluate<long>("9007199254740993"));
        Assert.Equal(1234567890123456789L, smolt.Evaluate<long>("1234567890123456789"));
        Assert.Equal("9223372036854775807", smolt.Evaluate<string>("str(big)"));
    }

    [Fact]
    public void A_script_number_converts_to_a_dotnet_double_or_int()
    {
        SmoltLang smolt = Loaded("");
        smolt.SetGlobal("half", new Func<double, double>(x => x / 2));
        smolt.SetGlobal("twice", new Func<int, int>(x => x * 2));
        smolt.SetGlobal("tax", new Func<decimal, decimal>(x => x * 0.2m));

        Assert.Equal(0.05, smolt.Evaluate("half(0.1)"));
        Assert.Equal(6m, smolt.Evaluate("twice(3.0)"));
        Assert.Equal(true, smolt.Evaluate("tax(19.99) == 3.998"));
        Assert.Contains(
            "whole number",
            Assert.Throws<ScriptException>(() => smolt.Evaluate("twice(1.5)")).Message
        );
    }

    [Fact]
    public void A_module_asking_for_object_gets_a_decimal_or_a_double()
    {
        SmoltLang smolt = Loaded("");
        smolt.SetGlobal(
            "kind",
            new Func<object?, string>(value => value?.GetType().Name ?? "null")
        );

        Assert.Equal("Decimal", smolt.Evaluate<string>("kind(0.1)"));
        Assert.Equal("Double", smolt.Evaluate<string>("kind(Math.sqrt(2))"));
    }
}
