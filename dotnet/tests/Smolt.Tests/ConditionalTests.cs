namespace Smolt.Tests;

public class ConditionalTests
{
    [Fact]
    public void Ternary_picks_a_branch_and_evaluates_only_that_one()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun loud(x) { print("evaluated " + x); return x; }
            print(1 > 0 ? "yes" : "no");
            print(nil ? loud("a") : loud("b"));
            """
        );

        Assert.Equal(["yes", "evaluated b", "b"], result.Output);
    }

    [Fact]
    public void Ternaries_chain_to_the_right()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun sign(n) => n > 0 ? "positive" : n < 0 ? "negative" : "zero";
            """.Replace("fun sign(n) =>", "let sign = (n) =>")
                + """

                print(sign(3)); print(sign(-1)); print(sign(0));
                """
        );

        Assert.Equal(["positive", "negative", "zero"], result.Output);
        Assert.False(result.HasError, result.Errors);
    }

    [Fact]
    public void Coalesce_replaces_only_nil()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let m = Map(); m["a"] = false;
            print(m["missing"] ?? "default");
            print(m["a"] ?? "default");
            print(0 ?? 1);
            print(nil ?? nil ?? 3);
            """
        );

        Assert.Equal(["default", "false", "0", "3"], result.Output);
    }

    [Fact]
    public void Coalesce_evaluates_the_right_side_only_when_needed()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun fallback() { print("called"); return 2; }
            print(1 ?? fallback());
            print(nil ?? fallback());
            """
        );

        Assert.Equal(["1", "called", "2"], result.Output);
    }

    [Fact]
    public void Coalesce_applies_after_a_pipe_and_ternary_after_both()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun nothing(x) { return nil; }
            print(5 |> nothing ?? "none");
            print(nil ?? 0 ? "truthy" : "falsy");
            """
        );

        Assert.Equal(["none", "truthy"], result.Output);
    }

    [Fact]
    public void A_missing_colon_is_reported()
    {
        RunResult result = SmoltRunner.RunOnce("print(true ? 1);");

        Assert.True(result.HasError);
        Assert.Contains("Expect ':'", result.Errors);
    }
}
