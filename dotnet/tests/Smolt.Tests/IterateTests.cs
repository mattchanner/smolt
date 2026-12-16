namespace Smolt.Tests;

/// <summary>"for (let x in obj)" over an instance whose class has iterate().</summary>
public class IterateTests
{
    [Fact]
    public void A_loop_runs_over_what_iterate_returns()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Basket {
                init() { self.items = [] }
                add(item) { self.items.add(item); return self }
                iterate() { return self.items }
            }
            let basket = Basket().add("apple").add("pear")
            for (let item in basket) print(item)
            """
        );
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        Assert.Equal(["apple", "pear"], result.Output);
    }

    [Fact]
    public void Iterate_is_inherited_and_can_return_a_map_to_destructure()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Table {
                init() { self.rows = { a: 1, b: 2 } }
                iterate() { return self.rows.entries() }
            }
            class Totals < Table {}
            for (let [key, value] in Totals()) print("${key}=${value}")
            """
        );
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        Assert.Equal(["a=1", "b=2"], result.Output);
    }

    [Fact]
    public void Iterate_must_return_a_collection()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Odd { iterate() { return 5 } }
            for (let x in Odd()) print(x)
            """
        );
        Assert.True(result.HasRuntimeError);
        Assert.Contains(
            "Odd.iterate() must return a list, set, map, string or generator, not a number.",
            result.Errors
        );
        Assert.Contains("[line 2]", result.Errors);
    }

    [Fact]
    public void An_instance_without_iterate_cannot_be_looped_over()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Plain {}
            for (let x in Plain()) print(x)
            """
        );
        Assert.True(result.HasRuntimeError);
        Assert.Contains(
            "Can only loop over a list, set, map, string, generator or an instance with iterate(), not an instance of Plain.",
            result.Errors
        );
    }
}
