using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>"fun log(level, ...parts)", "f(...args)", "[...a, ...b]" and "{ ...defaults, ...options }".</summary>
public class RestAndSpreadTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private static string Fails(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.True(result.HasError || result.HasRuntimeError, "expected an error");
        return result.Errors;
    }

    [Fact]
    public void A_rest_parameter_collects_the_remaining_arguments()
    {
        Assert.Equal(
            ["info: [\"a\", \"b\"]", "warn: []"],
            Run(
                """
                fun log(level, ...parts) {
                    print("${level}: ${parts}")
                }
                log("info", "a", "b")
                log("warn")
                """
            )
        );
    }

    [Fact]
    public void Defaults_come_before_the_rest()
    {
        Assert.Equal(
            ["1 10 []", "1 2 [3, 4]"],
            Run(
                """
                fun f(a, b = 10, ...more) {
                    print("${a} ${b} ${more}")
                }
                f(1)
                f(1, 2, 3, 4)
                """
            )
        );
    }

    [Fact]
    public void Too_few_arguments_before_the_rest_is_an_error()
    {
        string errors = Fails(
            """
            fun log(level, ...parts) { print(level) }
            log()
            """
        );
        Assert.Contains("Expected at least 1 argument but got 0.", errors);
        Assert.Contains("[line 2]", errors);
    }

    [Fact]
    public void Lambdas_and_methods_take_a_rest_parameter()
    {
        Assert.Equal(
            ["3", "6", "[1, 1]"],
            Run(
                """
                let count = (...xs) => xs.count
                print(count(1, 2, 3))
                class Sum {
                    total(...xs) { return xs.reduce((a, b) => a + b, 0) }
                }
                print(Sum().total(1, 2, 3))
                print([1, 2].map((...xs) => xs.count))
                """
            )
        );
    }

    [Fact]
    public void A_list_or_a_set_spreads_into_the_arguments()
    {
        Assert.Equal(
            ["3", "1 [2, 3]", "2"],
            Run(
                """
                fun add(a, b) { return a + b }
                print(add(...[1, 2]))
                fun show(a, ...rest) { print("${a} ${rest}") }
                let args = [2]
                show(1, ...args, 3)
                fun one(a) { return a }
                print(one(...Set([2])))
                """
            )
        );
    }

    [Fact]
    public void Spread_arguments_are_checked_against_the_arity()
    {
        Assert.Contains(
            "Expected 2 arguments but got 3.",
            Fails(
                """
                fun add(a, b) { return a + b }
                add(...[1, 2, 3])
                """
            )
        );
    }

    [Fact]
    public void Lists_spread_into_a_list_literal()
    {
        Assert.Equal(
            ["[1, 2, 3, 4, 5]", "[]"],
            Run(
                """
                let a = [1, 2]
                let b = [3, 4]
                print([...a, ...b, 5])
                print([...[]])
                """
            )
        );
    }

    [Fact]
    public void Maps_merge_and_later_entries_win()
    {
        Assert.Equal(
            ["dark 14 true", "light"],
            Run(
                """
                let defaults = { theme: "light", size: 12 }
                let options = { size: 14, wrap: true }
                let merged = { ...defaults, ...options, theme: "dark" }
                print("${merged["theme"]} ${merged["size"]} ${merged["wrap"]}")
                print({ theme: "dark", ...defaults }["theme"])
                """
            )
        );
    }

    [Fact]
    public void Spreading_something_else_is_an_error()
    {
        Assert.Contains(
            "Only a list, a set or a generator can be spread here, not a number.",
            Fails("print([...5])")
        );
        Assert.Contains("Only a map can be spread into a map", Fails("print({ ...[1] })"));
    }

    [Theory]
    [InlineData("fun f(...a, b) {}", "The '...' parameter must be the last.")]
    [InlineData("fun f(...a = []) {}", "A '...' parameter can't have a default value")]
    [InlineData("fun f(...) {}", "Expect a parameter name after '...'.")]
    public void Rest_parameters_are_checked_by_the_parser(string source, string message)
    {
        Assert.Contains(message, Fails(source));
    }

    [Fact]
    public void Help_and_signatures_show_the_rest_parameter()
    {
        Assert.Contains(
            "log(level, ...parts)",
            string.Join(
                "\n",
                Run(
                    """
                    fun log(level, ...parts) {}
                    help(log)
                    """
                )
            )
        );

        LanguageService service = LanguageService.Create(
            "fun log(level, ...parts) {}\nlog(1, 2, 3"
        );
        SignatureHelp? help = service.GetSignatureHelp(2, 11);
        Assert.Equal("log(level, ...parts)", help?.Signatures.Single().Label);
        Assert.Equal(1, help?.ActiveParameter);
    }
}
