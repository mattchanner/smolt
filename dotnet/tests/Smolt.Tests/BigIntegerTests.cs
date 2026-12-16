using System.Numerics;
using Smolt.Runtime;

namespace Smolt.Tests;

/// <summary>Whole numbers stay exact however big they get.</summary>
public class BigIntegerTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.Equal("", result.Errors);
        return result.Output;
    }

    private static string Print(string expression) => Assert.Single(Run($"print({expression})"));

    [Theory]
    [InlineData("2 ** 100", "1267650600228229401496703205376")]
    [InlineData("10 ** 30", "1000000000000000000000000000000")]
    [InlineData("79228162514264337593543950335 + 1", "79228162514264337593543950336")]
    [InlineData("-79228162514264337593543950335 - 1", "-79228162514264337593543950336")]
    [InlineData("2 ** 100 - 2 ** 100 + 7", "7")]
    [InlineData("2 ** 100 * 2 ** 100 == 2 ** 200", "true")]
    [InlineData("2 ** 100 / 2 ** 98", "4")]
    [InlineData("(2 ** 100 + 1) % 7", "3")]
    [InlineData("-(2 ** 100)", "-1267650600228229401496703205376")]
    [InlineData("(-(2 ** 100)).abs()", "1267650600228229401496703205376")]
    [InlineData("(2 ** 100).floor()", "1267650600228229401496703205376")]
    [InlineData("type(2 ** 100)", "number")]
    [InlineData("123456789012345678901234567890123", "123456789012345678901234567890123")]
    [InlineData(
        "num(\"-123456789012345678901234567890123\")",
        "-123456789012345678901234567890123"
    )]
    public void Whole_numbers_past_a_decimal_stay_exact(string expression, string expected) =>
        Assert.Equal(expected, Print(expression));

    [Fact]
    public void A_factorial_is_exact()
    {
        string[] output = Run(
            """
            let x = 1
            for (let i in range(1, 31)) x *= i
            print(x)
            print(x / 30 / 29)
            """
        );

        Assert.Equal(
            ["265252859812191058636308480000000", "304888344611713860501504000000"],
            output
        );
    }

    [Theory]
    [InlineData("2 ** 100 > 2 ** 99", "true")]
    [InlineData("-(2 ** 100) < 5", "true")]
    [InlineData("2 ** 100 > 79228162514264337593543950335.5", "true")]
    [InlineData("-(2 ** 100) < -0.5", "true")]
    [InlineData("2 ** 100 == 2 ** 100", "true")]
    [InlineData("2 ** 100 == 2 ** 100 + 1", "false")]
    [InlineData("2 ** 100 == 1.2676506002282294E+30", "true")]
    [InlineData("Set([2 ** 100, 2 ** 100]).count", "1")]
    [InlineData(
        "[2 ** 101, 5, 2 ** 100].sort()",
        "[5, 1267650600228229401496703205376, 2535301200456458802993406410752]"
    )]
    public void Big_numbers_compare_and_hash_by_value(string expression, string expected) =>
        Assert.Equal(expected, Print(expression));

    [Theory]
    [InlineData("(2 ** 100) / 3", "4.2255020007607644E+29")]
    [InlineData("(2 ** 100) + 0.5", "1.2676506002282294E+30")]
    [InlineData("2 ** -5000000", "0")]
    public void A_result_that_isnt_whole_becomes_a_double(string expression, string expected) =>
        Assert.Equal(expected, Print(expression));

    [Fact]
    public void A_huge_power_is_an_error_rather_than_a_long_wait()
    {
        RunResult result = SmoltRunner.RunOnce("print(2 ** 10000000)");

        Assert.Contains("The result of the power would be too big", result.Errors);
        Assert.Contains("[line 1]", result.Errors);
    }

    [Theory]
    [InlineData("str(2 ** 70, 16)", "400000000000000000")]
    [InlineData("num(\"ffffffffffffffffffffffffff\", 16)", "20282409603651670423947251286015")]
    [InlineData("\"{:N0}\".format(2 ** 70)", "1,180,591,620,717,411,303,424")]
    [InlineData("\"{:x}\".format(2 ** 70)", "400000000000000000")]
    [InlineData("\"{:x}\".format(-1)", "ffffffffffffffff")]
    [InlineData("(2 ** 100).fixed(2)", "1267650600228229401496703205376.00")]
    public void Big_numbers_convert_to_and_from_text(string expression, string expected) =>
        Assert.Equal(expected, Print(expression));

    [Fact]
    public void Json_reads_and_writes_big_numbers_exactly()
    {
        string[] output = Run(
            """
            print(Json.stringify([2 ** 80]))
            print(Json.parse("[1000000000000000000000000000000000001]")[0] + 1)
            """
        );

        Assert.Equal(
            ["[1208925819614629174706176]", "1000000000000000000000000000000000002"],
            output
        );
    }

    [Fact]
    public void Bitwise_operators_say_a_big_number_doesnt_fit_in_64_bits()
    {
        RunResult result = SmoltRunner.RunOnce("print(2 ** 100 & 1)");

        Assert.Contains("fit in 64 bits", result.Errors);
    }

    [Fact]
    public void A_host_gets_and_gives_BigIntegers()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.SetGlobal("big", BigInteger.Pow(3, 80));

        Assert.Equal(BigInteger.Pow(3, 81), smolt.Evaluate<BigInteger>("big * 3"));
        Assert.Equal(BigInteger.Pow(2, 100), smolt.Evaluate<object>("2 ** 100"));
    }
}
