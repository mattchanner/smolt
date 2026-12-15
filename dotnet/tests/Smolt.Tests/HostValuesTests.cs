using Smolt.Modules;

namespace Smolt.Tests;

/// <summary>A host application giving scripts its own values, functions and modules.</summary>
public class HostValuesTests
{
    public sealed class Order(int id, decimal total)
    {
        public int Id { get; } = id;
        public decimal Total { get; } = total;
        public List<string> Notes { get; } = [];

        public decimal Discounted(double percent) => Total * (decimal)(1 - percent / 100);

        public void Note(string text) => Notes.Add(text);
    }

    [SmoltModule("Tax")]
    public static class TaxModule
    {
        [Doc("The standard rate, as a fraction.")]
        public static double Rate => 0.2;

        [Doc("Adds tax to an amount.")]
        public static double Add(double amount) => amount * (1 + Rate);
    }

    [SmoltModule("Counter")]
    public sealed class CounterModule(int start)
    {
        public int Count { get; private set; } = start;

        [Doc("Counts one more and returns the count.")]
        public int Next() => ++Count;
    }

    private static (SmoltLang Smolt, StringWriter Output, StringWriter Errors) Create()
    {
        StringWriter output = new(),
            errors = new();
        return (new SmoltLang(output, errors), output, errors);
    }

    private static string[] Lines(StringWriter output) =>
        output
            .ToString()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.TrimEnd('\r'))
            .ToArray();

    private static string[] Run(
        SmoltLang smolt,
        StringWriter output,
        StringWriter errors,
        string source
    )
    {
        smolt.Run(source);
        Assert.False(smolt.HasError || smolt.HasRuntimeError, errors.ToString());
        return Lines(output);
    }

    [Fact]
    public void Plain_values_become_smolt_values()
    {
        var (smolt, output, errors) = Create();
        smolt.SetGlobal("limit", 3);
        smolt.SetGlobal("region", "north");
        smolt.SetGlobal("enabled", true);
        smolt.SetGlobal("tags", new List<string> { "a", "b" });
        smolt.SetGlobal("prices", new Dictionary<string, object?> { ["tea"] = 1.5 });
        smolt.SetGlobal("nothing", null);

        Assert.Equal(
            ["4", "NORTH", "false", "[\"a\", \"b\", \"c\"]", "1.5", "nil"],
            Run(
                smolt,
                output,
                errors,
                """
                print(limit + 1)
                print(region.upper())
                print(!enabled)
                tags.add("c")
                print(tags)
                print(prices["tea"])
                print(nothing)
                """
            )
        );
    }

    [Fact]
    public void An_object_is_used_through_its_properties_and_methods()
    {
        var (smolt, output, errors) = Create();
        Order order = new(7, 200m);
        smolt.SetGlobal("order", order);

        Assert.Equal(
            ["7 200", "180", "object"],
            Run(
                smolt,
                output,
                errors,
                """
                print("${order.id} ${order.total}")
                print(order.discounted(10))
                order.note("checked")
                print(type(order))
                """
            )
        );
        Assert.Equal(["checked"], order.Notes);
    }

    [Fact]
    public void A_delegate_becomes_a_function()
    {
        var (smolt, output, errors) = Create();
        List<string> logged = [];
        smolt.SetGlobal(
            "log",
            (string text) => logged.Add(text),
            "Writes a line to the host's log."
        );
        smolt.SetGlobal("add", (double a, double b) => a + b);
        smolt.SetGlobal("where", (IScriptContext context) => context.Arguments.Count);

        Assert.Equal(
            ["5", "0"],
            Run(
                smolt,
                output,
                errors,
                """
                log("started")
                print(add(2, 3))
                print(where())
                """
            )
        );
        Assert.Equal(["started"], logged);

        smolt.Run("log(5)");
        Assert.Contains("log expects a string for text but got a number.", errors.ToString());
    }

    [Fact]
    public void Help_describes_what_the_host_added()
    {
        var (smolt, output, errors) = Create();
        smolt.SetGlobal("log", (string text) => { }, "Writes a line to the host's log.");
        smolt.AddModule(typeof(TaxModule));

        string[] lines = Run(
            smolt,
            output,
            errors,
            """
            help(log)
            help()
            print(dir(Tax))
            """
        );

        Assert.Equal("log(text)", lines[0]);
        Assert.Equal("    Writes a line to the host's log.", lines[1]);
        Assert.Contains(lines, l => l.Contains("Tax") && l.Contains("Math"));
        Assert.Contains(lines, l => l.Contains("log") && l.Contains("range"));
        Assert.Equal("[\"add\", \"rate\"]", lines[^1]);
    }

    [Fact]
    public void A_static_module_class_is_added_by_its_type()
    {
        var (smolt, output, errors) = Create();
        smolt.AddModule(typeof(TaxModule));

        Assert.Equal(
            ["0.2", "120"],
            Run(
                smolt,
                output,
                errors,
                """
                print(Tax.rate)
                print(Tax.add(100).round())
                """
            )
        );
    }

    [Fact]
    public void Each_script_can_have_its_own_module_instance()
    {
        var (first, firstOutput, firstErrors) = Create();
        var (second, secondOutput, secondErrors) = Create();
        CounterModule counter = new(10);
        first.AddModule(counter);
        second.AddModule(new CounterModule(0), "Tally");

        Assert.Equal(
            ["11", "12", "12"],
            Run(
                first,
                firstOutput,
                firstErrors,
                """
                print(Counter.next())
                print(Counter.next())
                print(Counter.count)
                """
            )
        );
        Assert.Equal(["1"], Run(second, secondOutput, secondErrors, "print(Tally.next())"));
        Assert.Equal(12, counter.Count);
    }

    [Fact]
    public void Host_values_stay_through_a_reset_and_reach_imported_files()
    {
        string folder = Path.Combine(
            Path.GetTempPath(),
            "smolt-host",
            Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(
                Path.Combine(folder, "rules.smolt"),
                "fun limited(n) { return Math.min(n, limit) }"
            );
            var (smolt, output, errors) = Create();
            smolt.BaseDirectory = folder;
            smolt.SetGlobal("limit", 5);
            smolt.Reset();

            Assert.Equal(
                ["5"],
                Run(
                    smolt,
                    output,
                    errors,
                    """
                    import "rules.smolt" as rules
                    print(rules.limited(9))
                    """
                )
            );
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("2fast")]
    [InlineData("has space")]
    [InlineData("let")]
    public void Names_must_be_ones_a_script_can_write(string name)
    {
        Assert.Throws<ArgumentException>(() => new SmoltLang().SetGlobal(name, 1));
    }

    [Fact]
    public void An_instance_module_needs_a_name()
    {
        Assert.Throws<ArgumentException>(() => new SmoltLang().AddModule(new Order(1, 1m)));
        Assert.Throws<ArgumentException>(() => new SmoltLang().AddModule(typeof(Order)));
    }
}
