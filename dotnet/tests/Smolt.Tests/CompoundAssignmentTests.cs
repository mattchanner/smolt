namespace Smolt.Tests;

public class CompoundAssignmentTests
{
    [Fact]
    public void Each_operator_updates_a_variable_and_gives_the_new_value()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let n = 10;
            n += 5; print(n);
            n -= 3; print(n);
            n *= 2; print(n);
            n /= 4; print(n);
            n %= 4; print(n);
            print(n += 1);
            """
        );

        Assert.Equal(["15", "12", "24", "6", "2", "3"], result.Output);
        Assert.False(result.HasError, result.Errors);
    }

    [Fact]
    public void Plus_equals_joins_strings_and_appends_to_lists()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let s = "a"; s += 1; s += "b"; print(s);
            let items = [1]; items += 2; items += [3]; print(items);
            """
        );

        Assert.Equal(["a1b", "[1, 2, 3]"], result.Output);
    }

    [Fact]
    public void Works_on_locals_fields_and_items()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Counter { init() { self.count = 0; } bump() { self.count += 2; return self; } }
            fun f() { let total = 1; total *= 7; return total; }
            let c = Counter(); c.bump().bump(); print(c.count);
            print(f());
            let scores = Map(); scores["ada"] = 1; scores["ada"] += 4; print(scores["ada"]);
            let xs = [1, 2]; xs[1] -= 5; print(xs);
            """
        );

        Assert.Equal(["4", "7", "5", "[1, -3]"], result.Output);
        Assert.False(result.HasError, result.Errors);
    }

    [Fact]
    public void The_target_and_index_are_evaluated_once()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let calls = 0;
            let xs = [10, 20];
            fun which() { calls++; return 1; }
            xs[which()] += 1;
            print(xs); print(calls);
            """
        );

        Assert.Equal(["[10, 21]", "1"], result.Output);
    }

    [Fact]
    public void An_invalid_target_is_a_syntax_error()
    {
        RunResult result = SmoltRunner.RunOnce("1 += 2;");

        Assert.True(result.HasError);
        Assert.Contains("Invalid assignment target", result.Errors);
    }

    [Fact]
    public void A_type_error_is_reported_at_the_operator()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let n = nil;
            n -= 1;
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("line 2", result.Errors);
    }
}
