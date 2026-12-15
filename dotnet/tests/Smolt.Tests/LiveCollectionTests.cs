using System.Collections.ObjectModel;

namespace Smolt.Tests;

/// <summary>Lists and dictionaries from the host are used in place, so a script's changes reach the host.</summary>
public class LiveCollectionTests
{
    public sealed class Line(string product, decimal price)
    {
        public string Product { get; } = product;
        public decimal Price { get; set; } = price;
    }

    public sealed class Order
    {
        public List<Line> Lines { get; } = [new("tea", 2.5m)];
        public List<int> Quantities { get; } = [1, 2];
        public List<decimal> Prices { get; } = [1.5m];
        public Dictionary<string, int> Stock { get; } = new() { ["tea"] = 3 };
        public IList<string> Tags { get; } = new Collection<string> { "new" };
        public int[] Codes { get; } = [7, 8];
        public IReadOnlyList<string> Fixed { get; } = new List<string> { "a" }.AsReadOnly();

        public static int Total(List<int> numbers) => numbers.Sum();

        public static bool Same(List<int> numbers, Order order) =>
            ReferenceEquals(numbers, order.Quantities);
    }

    private static SmoltRunner Host(Order order)
    {
        SmoltRunner runner = new();
        runner.Smolt.SetGlobal("order", order);
        runner.Smolt.AddType<Line>();
        runner.Smolt.AddType<Order>();
        return runner;
    }

    private static string[] Output(SmoltRunner runner, string source)
    {
        RunResult result = runner.Run(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    [Fact]
    public void Changes_to_a_hosts_list_reach_the_host()
    {
        Order order = new();
        Output(
            Host(order),
            """
            order.lines.add(Line("cake", 4))
            order.quantities.add(3)
            order.quantities[0] = 10
            order.quantities.remove(1)
            order.prices.add(0.1 + 0.2)
            order.tags.insert(0, "hot")
            """
        );

        Assert.Equal(["tea", "cake"], order.Lines.Select(l => l.Product));
        Assert.Equal([10, 3], order.Quantities);
        Assert.Equal([1.5m, 0.3m], order.Prices);
        Assert.Equal(["hot", "new"], order.Tags);
    }

    [Fact]
    public void Changes_to_a_hosts_dictionary_reach_the_host()
    {
        Order order = new();
        Output(
            Host(order),
            """
            order.stock["cake"] = 2
            order.stock.tea += 1
            order.stock.remove("nothing")
            """
        );

        Assert.Equal(new Dictionary<string, int> { ["tea"] = 4, ["cake"] = 2 }, order.Stock);
    }

    [Fact]
    public void A_wrapped_list_works_as_any_list()
    {
        Assert.Equal(
            [
                "[1, 2]",
                "2",
                "3",
                "1",
                "2",
                "true",
                "true",
                "[1, 2, 3]",
                "[2, 1]",
                "[1, 2, 2]",
                "3",
                "true",
                "[2, 4]",
                "2",
            ],
            Output(
                Host(new Order()),
                """
                let q = order.quantities
                print(q)
                print(q.count)
                q.forEach((n) => nil)
                let total = 0
                for (let n in q) total += n
                print(total)
                print(q[0])
                print(q[-1])
                print(2 in q)
                print(q == [1, 2])
                print(q + [3])
                print(q.slice().reverse())
                print([...q, 2])
                print(Math.max(...q) + 1)
                print(q.contains(1))
                print(q.map((n) => n * 2))
                print(q.count)
                """
            )
        );
    }

    [Fact]
    public void Sort_and_reverse_change_the_hosts_list_in_place()
    {
        Order order = new();
        order.Quantities.AddRange([5, 3]);
        Output(Host(order), "order.quantities.sort()\norder.tags.add(\"a\")\norder.tags.sort()");
        Assert.Equal([1, 2, 3, 5], order.Quantities);
        Assert.Equal(["a", "new"], order.Tags);

        Output(Host(order), "order.quantities.reverse()");
        Assert.Equal([5, 3, 2, 1], order.Quantities);
    }

    [Fact]
    public void A_value_the_list_cannot_hold_is_an_error_that_says_so()
    {
        SmoltRunner runner = Host(new Order());

        Assert.Contains(
            "The item must be a whole number, not 1.5.",
            runner.Run("order.quantities.add(1.5)").Errors
        );
        Assert.Contains(
            "The item must be a number, not a string.",
            runner.Run("order.quantities.add(\"two\")").Errors
        );
        Assert.Contains(
            "The item must be a number, not nil.",
            runner.Run("order.quantities[0] = nil").Errors
        );
        Assert.Contains(
            "The value must be a number, not a string.",
            runner.Run("order.stock.tea = \"lots\"").Errors
        );
        Assert.Contains(
            "The keys of this map must be strings, not a number.",
            runner.Run("order.stock[1] = 1").Errors
        );
    }

    [Fact]
    public void Arrays_and_read_only_lists_are_copied()
    {
        Order order = new();
        Assert.Equal(
            ["[7, 8, 9]", "[\"a\", \"b\"]"],
            Output(
                Host(order),
                """
                let codes = order.codes
                codes.add(9)
                print(codes)
                let fixed = order.fixed
                fixed.add("b")
                print(fixed)
                """
            )
        );

        Assert.Equal([7, 8], order.Codes);
        Assert.Equal(["a"], order.Fixed);
    }

    [Fact]
    public void A_wrapped_list_goes_back_to_net_as_itself()
    {
        Order order = new();
        SmoltRunner runner = Host(order);

        Assert.Equal(
            ["3", "true"],
            Output(
                runner,
                """
                print(Order.total(order.quantities))
                print(Order.same(order.quantities, order))
                """
            )
        );
        Assert.Same(order.Quantities, runner.Smolt.Evaluate<List<int>>("order.quantities"));
    }

    [Fact]
    public void A_hosts_list_given_with_SetGlobal_is_live()
    {
        List<string> names = ["Ada"];
        Dictionary<string, object?> settings = new() { ["volume"] = 3 };
        SmoltRunner runner = new();
        runner.Smolt.SetGlobal("names", names);
        runner.Smolt.SetGlobal("settings", settings);

        Output(runner, "names.add(\"Grace\")\nsettings.theme = \"dark\"\nsettings.volume += 1");

        Assert.Equal(["Ada", "Grace"], names);
        Assert.Equal("dark", settings["theme"]);
        Assert.Equal(4m, settings["volume"]);
    }

    [Fact]
    public void Objects_read_from_a_hosts_list_are_equal_to_themselves()
    {
        Assert.Equal(
            ["true", "0"],
            Output(
                Host(new Order()),
                """
                print(order.lines[0] == order.lines[0])
                print(order.lines.indexOf(order.lines[0]))
                """
            )
        );
    }
}
