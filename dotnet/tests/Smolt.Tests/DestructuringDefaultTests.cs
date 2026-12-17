using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Defaults in list and map patterns: "let { retries = 3 } = options".</summary>
public class DestructuringDefaultTests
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

    [Fact]
    public void A_map_pattern_default_fills_a_missing_or_nil_key()
    {
        Assert.Equal(
            ["5 30 true"],
            Output(
                """
                let options = { retries: 5, verbose: nil }
                let { retries = 3, timeout = 30, verbose = true } = options
                print(retries, timeout, verbose)
                """
            )
        );
    }

    [Fact]
    public void A_renamed_key_takes_a_default()
    {
        Assert.Equal(
            ["none Ada"],
            Output(
                """
                let { email: address = "none", "full name": name = "?" } = { "full name": "Ada" }
                print(address, name)
                """
            )
        );
    }

    [Fact]
    public void A_list_pattern_default_fills_a_missing_item()
    {
        Assert.Equal(
            ["1 0", "1 2", "1 0"],
            Output(
                """
                let [a, b = 0] = [1]
                print(a, b)
                let [c, d = 0] = [1, 2]
                print(c, d)
                let [e, f = 0] = [1, nil]
                print(e, f)
                """
            )
        );
    }

    [Fact]
    public void A_default_is_worked_out_only_when_needed_and_may_use_earlier_names()
    {
        Assert.Equal(
            ["called", "4 8", "6 7"],
            Output(
                """
                fun fallback(n) {
                    print("called")
                    return n * 2
                }
                let [a, b = fallback(a)] = [4]
                print(a, b)
                let [c, d = fallback(c)] = [6, 7]
                print(c, d)
                """
            )
        );
    }

    [Fact]
    public void Defaults_work_in_for_loops_and_parameters_of_match()
    {
        Assert.Equal(
            ["a 1", "b 0", "short 9"],
            Output(
                """
                for (let [name, count = 0] in [["a", 1], ["b"]])
                    print(name, count)
                match ([9]) {
                    [x, y = 0, z = 0] => print("short", x)
                    _ => print("other")
                }
                """
            )
        );
    }

    [Fact]
    public void Too_few_or_too_many_items_is_still_an_error()
    {
        Assert.Contains(
            "Expected a list of 1 to 2 items to unpack but got 3.",
            Error("let [a, b = 0] = [1, 2, 3]")
        );
        Assert.Contains(
            "Expected a list of 2 to 3 items to unpack but got 1.",
            Error("let [a, b, c = 0] = [1]")
        );
    }

    [Fact]
    public void A_rest_follows_defaults()
    {
        Assert.Equal(
            ["1 0 []", "1 2 [3]"],
            Output(
                """
                let [a, b = 0, ...rest] = [1]
                print(a, b, rest)
                let [c, d = 0, ...more] = [1, 2, 3]
                print(c, d, more)
                """
            )
        );
    }

    [Fact]
    public void An_item_without_a_default_after_one_with_is_a_syntax_error()
    {
        Assert.Contains(
            "An item without a default can't follow one with a default.",
            Error("let [a = 1, b] = [1, 2]")
        );
    }

    [Fact]
    public void The_editor_reports_nothing_and_knows_the_names()
    {
        LanguageService service = LanguageService.Create(
            """
            let options = { retries: 5 }
            let { retries = 3, timeout = 30 } = options
            print(retries, timeout)
            """
        );

        Assert.Empty(service.Analysis.Diagnostics.Concat(service.GetNameDiagnostics()));
        Assert.Contains(service.GetOutline(), item => item.Name == "timeout");
    }
}
