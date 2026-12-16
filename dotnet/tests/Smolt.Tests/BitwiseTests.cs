namespace Smolt.Tests;

/// <summary>The bitwise operators, hexadecimal and binary literals, and numbers in other bases.</summary>
public class BitwiseTests
{
    private static string[] Output(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError, result.Errors);
        return result.Output;
    }

    private static string Error(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.True(result.HasError || result.HasRuntimeError, "expected an error");
        return result.Errors;
    }

    [Theory]
    [InlineData("6 & 3", "2")]
    [InlineData("6 | 3", "7")]
    [InlineData("6 ~ 3", "5")]
    [InlineData("~0", "-1")]
    [InlineData("~5", "-6")]
    [InlineData("1 << 10", "1024")]
    [InlineData("1024 >> 3", "128")]
    [InlineData("-16 >> 2", "-4")]
    [InlineData("-1 >> 100", "-1")]
    [InlineData("255 >> 64", "0")]
    [InlineData("1 << 62", "4611686018427387904")]
    [InlineData("-1 & 0xFF", "255")]
    [InlineData("0xFFFFFFFFFFFFFFFF & 0xF0", "240")]
    public void Operators_work_on_whole_numbers_as_64_bits(string expression, string expected)
    {
        Assert.Equal([expected], Output($"print({expression})"));
    }

    [Theory]
    // Looser than arithmetic, tighter than comparison: | then ~ then & then shifts.
    [InlineData("1 + 2 << 3", "24")]
    [InlineData("5 & 1 == 1", "true")]
    [InlineData("2 | 1 ~ 3 & 1", "2")]
    [InlineData("1 | 2 ~ 3", "1")]
    [InlineData("-~5", "6")]
    [InlineData("~-1", "0")]
    public void Precedence_follows_python(string expression, string expected)
    {
        Assert.Equal([expected], Output($"print({expression})"));
    }

    [Fact]
    public void Hexadecimal_and_binary_literals_are_exact_whole_numbers()
    {
        Assert.Equal(
            ["255", "10", "4294967295", "18446744073709551615", "true"],
            Output(
                "print(0xff)\nprint(0b1010)\nprint(0xFFFFFFFF)\nprint(0xFFFFFFFFFFFFFFFF)\nprint(0x10 == 16)"
            )
        );
    }

    [Theory]
    [InlineData("0xfg", "'g' isn't a hexadecimal digit.")]
    [InlineData("0b102", "'2' isn't a binary digit")]
    [InlineData("0x1FFFFFFFFFFFFFFFF", "too big")]
    public void Bad_literals_are_syntax_errors(string literal, string message)
    {
        Assert.Contains(message, Error($"print({literal})"));
    }

    [Fact]
    public void Compound_assignments_update_in_place()
    {
        Assert.Equal(
            ["259", "3", "12", "3", "[2]"],
            Output(
                """
                let x = 1
                x <<= 8
                x |= 3
                print(x)
                x &= 0xF
                print(x)
                x <<= 2
                print(x)
                x >>= 2
                print(x)
                let xs = [6]
                xs[0] &= 3
                print(xs)
                """
            )
        );
    }

    [Fact]
    public void A_crc_can_be_computed()
    {
        Assert.Equal(
            ["3421780262"],
            Output(
                """
                fun crc32(text) {
                    let crc = 0xFFFFFFFF
                    for (let c in text) {
                        crc = crc ~ c.code()
                        for (let k in range(8)) crc = (crc & 1) == 1 ? 0xEDB88320 ~ (crc >> 1) : crc >> 1
                    }
                    return crc ~ 0xFFFFFFFF
                }
                print(crc32("123456789"))
                """
            )
        );
    }

    [Theory]
    [InlineData("1.5 & 1", "'&' needs whole numbers, not 1.5.")]
    [InlineData("\"a\" | 1", "'|' needs whole numbers, not a string.")]
    [InlineData("1 << 64", "The result of '<<' doesn't fit in 64 bits.")]
    [InlineData("1 << -1", "'<<' can't shift by a negative count, -1.")]
    [InlineData("~nil", "'~' needs whole numbers, not nil.")]
    [InlineData("2 ** 70 & 1", "'&' needs whole numbers that fit in 64 bits")]
    public void Operands_must_be_whole_numbers_that_fit(string expression, string message)
    {
        Assert.Contains(message, Error($"print({expression})"));
    }

    [Fact]
    public void A_tilde_starting_a_line_starts_a_new_statement()
    {
        Assert.Equal(["1", "-3"], Output("let a = 1\nprint(a)\nprint(~2)"));
    }

    [Theory]
    [InlineData("str(255, 16)", "ff")]
    [InlineData("str(-10, 2)", "-1010")]
    [InlineData("str(0, 2)", "0")]
    [InlineData("str(35, 36)", "z")]
    [InlineData("str(0xFFFFFFFFFFFFFFFF, 16)", "ffffffffffffffff")]
    [InlineData("num(\"ff\", 16)", "255")]
    [InlineData("num(\"0xFF\", 16)", "255")]
    [InlineData("num(\"0b101\", 2)", "5")]
    [InlineData("num(\" -101 \", 2)", "-5")]
    [InlineData("num(\"12\", 2)", "nil")]
    [InlineData("num(\"\", 16)", "nil")]
    public void Numbers_convert_to_and_from_other_bases(string expression, string expected)
    {
        Assert.Equal([expected], Output($"print({expression})"));
    }

    [Theory]
    [InlineData("str(1.5, 2)", "needs a whole number, not 1.5.")]
    [InlineData("str(10, 1)", "The base must be from 2 to 36, not 1.")]
    [InlineData("num(\"1\", 37)", "The base must be from 2 to 36, not 37.")]
    [InlineData("num(5, 16)", "num(text, base) needs a string, not a number.")]
    public void Base_conversions_check_their_arguments(string expression, string message)
    {
        Assert.Contains(message, Error($"print({expression})"));
    }

    [Theory]
    [InlineData("\"A\".code()", "65")]
    [InlineData("\"abc\".code(2)", "99")]
    [InlineData("\"abc\".code(-1)", "99")]
    [InlineData("\"é\".code()", "233")]
    [InlineData("\"😀\".code()", "128512")]
    [InlineData("char(65)", "A")]
    [InlineData("char(128512)", "😀")]
    [InlineData("char(\"A\".code() + 2)", "C")]
    [InlineData("\"héllo\".reverse()", "olléh")]
    [InlineData("\"a😀b\".reverse()", "b😀a")]
    public void Characters_convert_to_and_from_codes(string expression, string expected)
    {
        Assert.Equal([expected], Output($"print({expression})"));
    }

    [Theory]
    [InlineData("\"\".code()", "the string is empty")]
    [InlineData("\"ab\".code(2)", "The index 2 is out of range (0 to 1).")]
    [InlineData("char(-1)", "-1 isn't a Unicode code point.")]
    [InlineData("char(55296)", "55296 isn't a Unicode code point.")]
    public void Codes_are_checked(string expression, string message)
    {
        Assert.Contains(message, Error($"print({expression})"));
    }
}
