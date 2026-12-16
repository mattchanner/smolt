using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>"for (let i, x in xs)" and "for (let k, v in m)".</summary>
public class ForIndexTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.Equal("", result.Errors);
        return result.Output;
    }

    [Fact]
    public void A_list_gives_each_position_and_item()
    {
        Assert.Equal(
            ["0 ada", "1 grace"],
            Run("for (let i, name in [\"ada\", \"grace\"]) print(i, name)")
        );
    }

    [Fact]
    public void A_map_gives_each_key_and_value()
    {
        Assert.Equal(
            ["ada 36", "grace 85"],
            Run("for (let name, age in { ada: 36, grace: 85 }) print(name, age)")
        );
    }

    [Fact]
    public void Strings_sets_and_generators_count_positions()
    {
        string[] output = Run(
            """
            for (const i, c in "hi") print(i, c)
            for (let i, x in Set([5, 6])) print(i, x)
            fun letters() {
                yield "x"
                yield "y"
            }
            for (let i, v in letters()) print(i, v)
            """
        );

        Assert.Equal(["0 h", "1 i", "0 5", "1 6", "0 x", "1 y"], output);
    }

    [Fact]
    public void The_item_may_be_a_pattern_and_the_position_skipped()
    {
        Assert.Equal(["3", "7"], Run("for (let _, [a, b] in [[1, 2], [3, 4]]) print(a + b)"));
    }

    [Fact]
    public void It_works_in_generators_and_closures_keep_their_pass()
    {
        string[] output = Run(
            """
            fun pairs() {
                for (let k, v in { a: 1, b: 2 }) yield "${k}=${v}"
            }
            print(pairs().toList())
            let fs = []
            for (let i, x in ["p", "q"]) fs = fs + [() => "${i}${x}"]
            print(fs[0](), fs[1]())
            """
        );

        Assert.Equal(["[\"a=1\", \"b=2\"]", "0p 1q"], output);
    }

    [Fact]
    public void Const_names_cant_be_assigned()
    {
        RunResult result = SmoltRunner.RunOnce("for (const i, x in [1]) i = 2");

        Assert.Contains("'i' is a constant, so it can't be assigned.", result.Errors);
    }

    [Fact]
    public void The_position_must_be_a_name()
    {
        RunResult result = SmoltRunner.RunOnce("for (let [a], x in [1]) print(x)");

        Assert.Contains("Expect a name before ','", result.Errors);
    }

    [Fact]
    public void The_editor_knows_both_names()
    {
        LanguageService service = LanguageService.Create(
            "for (let i, x in [1, 2]) {\n    print(i + x)\n}"
        );

        Assert.Empty(service.Analysis.Diagnostics);
        Assert.Empty(service.GetNameDiagnostics());
    }
}
