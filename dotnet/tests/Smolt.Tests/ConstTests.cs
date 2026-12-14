using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>const: variables that can't be assigned again, checked before the script runs.</summary>
public class ConstTests
{
    [Fact]
    public void A_constant_reads_like_a_variable()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            const rate = 0.2
            const [a, b] = [1, 2]
            const { name } = { name: "Ada" }
            fun withVat(n) { return n * (1 + rate) }
            print(withVat(10), a + b, name)
            for (const x in [1, 2]) print(x)
            """
        );

        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        Assert.Equal(["12 3 Ada", "1", "2"], result.Output);
    }

    [Theory]
    [InlineData("const rate = 0.2\nrate = 0.3")]
    [InlineData("const rate = 0.2\nrate += 1")]
    [InlineData("const rate = 0.2\nrate++")]
    [InlineData("const rate = 0.2\n--rate")]
    [InlineData("fun f() { rate = 1 }\nconst rate = 0.2")]
    [InlineData("fun f() {\n    const rate = 1\n    rate = 2\n}")]
    [InlineData("const [rate, other] = [1, 2]\nrate = 3")]
    [InlineData("for (const rate in [1]) rate = 2")]
    [InlineData("for (const rate = 0; rate < 3; rate++) { }")]
    public void Assigning_one_is_an_error_before_anything_runs(string source)
    {
        RunResult result = SmoltRunner.RunOnce("print(\"ran\")\n" + source);

        Assert.True(result.HasError);
        Assert.Empty(result.Output);
        Assert.Contains("'rate' is a constant, so it can't be assigned.", result.Errors);
    }

    [Fact]
    public void A_global_constant_cant_be_declared_again()
    {
        RunResult result = SmoltRunner.RunOnce("const rate = 1\nlet rate = 2");

        Assert.True(result.HasError);
        Assert.Contains("'rate' is a constant, so it can't be declared again.", result.Errors);
    }

    [Fact]
    public void A_local_of_the_same_name_may_be_assigned()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            const rate = 1
            fun f() {
                let rate = 2
                rate = 3
                return rate
            }
            print(f(), rate)
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["3 1"], result.Output);
    }

    [Fact]
    public void A_constants_contents_may_change()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            const items = [1]
            items.add(2)
            const user = { name: "Ada" }
            user.name = "Grace"
            print(items, user.name)
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["[1, 2] Grace"], result.Output);
    }

    [Fact]
    public void The_editor_reports_it_and_hover_says_const()
    {
        LanguageService service = LanguageService.Create("const rate = 0.2\nrate = 1\n");

        Assert.Contains(service.Analysis.Diagnostics, d =>
            d.Line == 2 && d.Message == "'rate' is a constant, so it can't be assigned."
        );
        Assert.Equal("const rate", service.GetHover(1, 8)?.Title.Split(':')[0]);
    }

    [Fact]
    public void A_constant_needs_a_value()
    {
        RunResult result = SmoltRunner.RunOnce("const rate\nprint(rate)");

        Assert.True(result.HasError);
        Assert.Contains("A constant needs a value: const name = value.", result.Errors);
    }

    [Fact]
    public void Const_is_a_keyword()
    {
        Assert.Contains("const", Parser.Scanner.Keywords);
        Assert.True(SmoltRunner.RunOnce("let const = 1").HasError);
    }
}
