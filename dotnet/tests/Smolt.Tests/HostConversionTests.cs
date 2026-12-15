using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>
/// A host's own types used from scripts: typed collections built from a script's lists and maps,
/// properties a script sets, and the .NET date types read as Date.
/// </summary>
public class HostConversionTests
{
    public enum Decision
    {
        Pending,
        Approve,
        Hold,
    }

    public sealed record Line(string Sku, int Quantity);

    public sealed class Order(string id, IReadOnlyList<Line> lines)
    {
        public string Id { get; } = id;
        public IReadOnlyList<Line> Lines { get; } = lines;
        public Decision Decision { get; set; }
        public decimal Discount { get; set; }
        public int Points { get; set; }
        public string? Note { get; set; }
        public string Code { get; set; } = "";
        public string Channel { get; init; } = "web";
        public List<string> Tags { get; set; } = [];
        public Dictionary<string, decimal> Extras { get; set; } = [];
        public DateOnly Placed { get; set; } = new(2026, 3, 1);
        public DateTime Seen { get; set; } = new(2026, 3, 1, 12, 30, 0, DateTimeKind.Utc);
        public DateTimeOffset Paid { get; set; } = new(2026, 3, 1, 9, 0, 0, TimeSpan.FromHours(2));

        public Line? Main => Lines.FirstOrDefault();

        public int Total() => Lines.Sum(l => l.Quantity);

        public static int Count(IEnumerable<int> numbers) => numbers.Count();

        public static int Sum(int[] numbers) => numbers.Sum();

        public static int Size(ICollection<string> names) => names.Count;

        public static string Join(IList<string> names) => string.Join("+", names);

        public static decimal Price(IReadOnlyDictionary<string, decimal> prices) =>
            prices.Values.Sum();

        public static int Deep(List<List<int>> rows) => rows.Sum(r => r.Sum());

        public static int Nulls(List<int?> numbers) => numbers.Count(n => n == null);

        public static string Day(DateOnly day) =>
            day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        public static string Moment(DateTime time) => $"{time:O}";

        public static TimeSpan Offset(DateTimeOffset moment) => moment.Offset;
    }

    private static SmoltRunner Host(Order? order = null)
    {
        SmoltRunner runner = new();
        runner.Smolt.AddType<Order>();
        runner.Smolt.AddType<Line>();
        runner.Smolt.AddType<Decision>();
        runner.Smolt.SetGlobal("order", order ?? Sample());
        return runner;
    }

    private static Order Sample() => new("A1", [new Line("tea", 2), new Line("cake", 1)]);

    private static string[] Output(SmoltRunner runner, string source)
    {
        RunResult result = runner.Run(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private static string Error(SmoltRunner runner, string source)
    {
        RunResult result = runner.Run(source);
        Assert.True(result.HasRuntimeError, string.Join("\n", result.Output));
        return result.Errors;
    }

    [Fact]
    public void A_script_makes_a_host_object_from_a_list_of_host_objects()
    {
        Assert.Equal(
            ["5", "B2"],
            Output(
                Host(),
                """
                let o = Order("B2", [Line("tea", 3), Line("cake", 2)])
                print(o.total())
                print(o.id)
                """
            )
        );
    }

    [Fact]
    public void A_list_read_from_a_host_object_goes_back_to_a_typed_parameter()
    {
        Assert.Equal(
            ["3"],
            Output(
                Host(),
                """
                print(Order("B2", order.lines).total())
                """
            )
        );
    }

    [Fact]
    public void A_list_converts_to_each_kind_of_typed_collection()
    {
        Assert.Equal(
            ["3", "6", "2", "a+b", "4", "10", "1"],
            Output(
                Host(),
                """
                print(Order.count([1, 2, 3]))
                print(Order.sum([1, 2, 3]))
                print(Order.size(["a", "b"]))
                print(Order.join(["a", "b"]))
                print(Order.price({ tea: 1.5, cake: 2.5 }))
                print(Order.deep([[1, 2], [3, 4]]))
                print(Order.nulls([1, nil, 3]))
                """
            )
        );
    }

    [Fact]
    public void An_item_that_does_not_fit_is_named_in_the_error()
    {
        SmoltRunner runner = Host();

        Assert.Contains(
            "Order expects a list of Line for lines, but lines[1] is a string.",
            Error(runner, """Order("B2", [Line("tea", 1), "cake"])""")
        );
        Assert.Contains(
            "Order.sum expects a list of numbers for numbers, but numbers[0] is nil.",
            Error(runner, "Order.sum([nil])")
        );
        Assert.Contains(
            "Order.price expects a map of numbers for prices, but prices[\"tea\"] is a string.",
            Error(runner, """Order.price({ tea: "free" })""")
        );
        Assert.Contains(
            "Order.price expects a map of numbers for prices, but prices has the key 1, which isn't a string.",
            Error(runner, "Order.price({ [1]: 2 })")
        );
        Assert.Contains(
            "Order.deep expects a list of list of numbers for rows, but rows[0][1] is a string.",
            Error(runner, """Order.deep([[1, "x"]])""")
        );
        Assert.Contains(
            "Order expects a list of Line for lines but got a string.",
            Error(runner, """Order("B2", "tea")""")
        );
    }

    [Fact]
    public void A_hosts_typed_collection_comes_out_of_a_conversion_for_the_host()
    {
        SmoltLang smolt = Host().Smolt;
        smolt.Run("""let names = ["a", "b"]""");

        Assert.Equal(["a", "b"], smolt.GetGlobal<List<string>>("names"));
        Assert.Equal(["a", "b"], smolt.GetGlobal<string[]>("names"));
        smolt.Run("""let mixed = ["a", 1]""");
        InvalidCastException error = Assert.Throws<InvalidCastException>(() =>
            smolt.GetGlobal<List<string>>("mixed")
        );
        Assert.Equal("'mixed' isn't a list of strings: mixed[1] is a number.", error.Message);
    }

    [Fact]
    public void A_script_sets_a_host_objects_properties()
    {
        Order order = Sample();
        Output(
            Host(order),
            """
            order.decision = Decision.Approve
            order.discount = 0.1 + 0.2
            order.note = "first"
            order.note = nil
            order.tags = ["gift", "rush"]
            order.extras = { wrap: 2.5 }
            """
        );

        Assert.Equal(Decision.Approve, order.Decision);
        Assert.Equal(0.3m, order.Discount);
        Assert.Null(order.Note);
        Assert.Equal(["gift", "rush"], order.Tags);
        Assert.Equal(2.5m, order.Extras["wrap"]);
    }

    [Fact]
    public void Compound_assignment_and_increments_set_a_host_property()
    {
        Order order = Sample();
        Assert.Equal(
            ["0", "2", "12"],
            Output(
                Host(order),
                """
                print(order.points++)
                print(++order.points)
                order.points += 10
                print(order.points)
                order.code += "SPRING"
                """
            )
        );

        Assert.Equal(12, order.Points);
        Assert.Equal("SPRING", order.Code);
    }

    [Fact]
    public void Setting_a_property_that_cannot_be_set_is_an_error_naming_it()
    {
        SmoltRunner runner = Host();

        Assert.Contains(
            "'id' is a read-only property of Order.",
            Error(runner, "order.id = \"B\"")
        );
        Assert.Contains(
            "'channel' is a read-only property of Order.",
            Error(runner, "order.channel = \"shop\"")
        );
        Assert.Contains(
            "'total' is a method of Order, which can't be set.",
            Error(runner, "order.total = 1")
        );
        Assert.Contains("Order has no property 'colour'.", Error(runner, "order.colour = \"red\""));
        Assert.Contains(
            "'id' is a read-only property of Order.",
            Error(runner, "order.id += \"B\"")
        );
        Assert.Contains("line 1", Error(runner, "order.id = \"B\""));
    }

    [Fact]
    public void A_value_of_the_wrong_type_for_a_property_is_an_error()
    {
        SmoltRunner runner = Host();

        Assert.Contains(
            "Order expects a Decision for decision but got a number.",
            Error(runner, "order.decision = 1")
        );
        Assert.Contains(
            "Order expects a string for code but got nil.",
            Error(runner, "order.code = nil")
        );
        Assert.Contains(
            "Order expects a list of strings for tags, but tags[0] is a number.",
            Error(runner, "order.tags = [1]")
        );
        Assert.Contains(
            "The points must be a whole number, not 1.5.",
            Error(runner, "order.points = 1.5")
        );
    }

    [Fact]
    public void The_net_date_types_read_as_dates()
    {
        Assert.Equal(
            [
                "2026-03-01T00:00:00Z",
                "2026-03-01T12:30:00Z",
                "2026-03-01T09:00:00+02:00",
                "Sunday",
                "true",
                "31",
            ],
            Output(
                Host(),
                """
                print(order.placed)
                print(order.seen)
                print(order.paid)
                print(order.placed.dayOfWeek)
                print(order.placed.isBefore(order.seen))
                print(order.placed.daysUntil(Date.of(2026, 4, 1)))
                """
            )
        );
    }

    [Fact]
    public void A_date_converts_back_to_the_net_date_types()
    {
        Order order = Sample();
        Assert.Equal(
            ["2026-12-25", "2026-12-25T10:00:00.0000000Z", "05:30:00"],
            Output(
                Host(order),
                """
                print(Order.day(Date.of(2026, 12, 25)))
                print(Order.moment(Date.parse("2026-12-25T12:00:00+02:00")))
                print(Order.offset(Date.parse("2026-12-25T12:00:00+05:30")))
                order.placed = order.placed.addDays(1)
                order.seen = Date.of(2027, 1, 2, 3, 4, 5)
                order.paid = Date.parse("2027-01-02T03:04:05-05:00")
                """
            )
        );

        Assert.Equal(new DateOnly(2026, 3, 2), order.Placed);
        Assert.Equal(new DateTime(2027, 1, 2, 3, 4, 5, DateTimeKind.Utc), order.Seen);
        Assert.Equal(DateTimeKind.Utc, order.Seen.Kind);
        Assert.Equal(new DateTimeOffset(2027, 1, 2, 3, 4, 5, TimeSpan.FromHours(-5)), order.Paid);
    }

    [Fact]
    public void A_DateOnly_takes_the_day_a_date_shows_in_its_own_offset()
    {
        Assert.Equal(
            ["2026-12-25"],
            Output(Host(), """print(Order.day(Date.parse("2026-12-25T23:30:00+05:00")))""")
        );
    }

    [Fact]
    public void Dates_go_between_host_and_script_through_the_hosting_API()
    {
        SmoltLang smolt = Host().Smolt;
        smolt.SetGlobal("joined", new DateOnly(2020, 5, 17));
        smolt.Run("let next = joined.addMonths(1)");

        Assert.Equal(new DateOnly(2020, 6, 17), smolt.GetGlobal<DateOnly>("next"));
        Assert.Equal(
            new DateTimeOffset(2020, 6, 17, 0, 0, 0, TimeSpan.Zero),
            smolt.GetGlobal<DateTimeOffset>("next")
        );
        Assert.Equal("2020", smolt.Evaluate("joined.year")?.ToString());
    }

    [Fact]
    public void A_wrong_value_for_a_date_says_a_Date_was_wanted()
    {
        Assert.Contains(
            "Order.day expects a Date for day but got a string.",
            Error(Host(), """Order.day("2026-12-25")""")
        );
    }

    [Fact]
    public void The_editor_does_not_report_setting_a_settable_host_property()
    {
        LanguageService service = Host()
            .Smolt.LanguageServiceFor(
                """
                order.decision = Decision.Hold
                order.points += 1
                order.points++
                """
            );

        Assert.Empty(service.GetNameDiagnostics());
    }

    [Fact]
    public void The_editor_reports_setting_a_read_only_host_property()
    {
        LanguageService service = Host()
            .Smolt.LanguageServiceFor(
                """
                order.id = "B"
                order.channel = "shop"
                order.points = 1
                let o = Order("C", [])
                o.id += "x"
                """
            );

        Assert.Equal(
            [
                "'id' is a read-only property of Order.",
                "'channel' is a read-only property of Order.",
                "'id' is a read-only property of Order.",
            ],
            service.GetNameDiagnostics().Select(d => d.Message)
        );
        Assert.Equal([1, 2, 5], service.GetNameDiagnostics().Select(d => d.Line));
    }

    [Fact]
    public void The_editor_completes_a_date_read_from_a_host_object()
    {
        LanguageService service = Host().Smolt.LanguageServiceFor("order.placed.");

        Assert.Contains("daysUntil", service.GetCompletions(1, 14).Items.Select(i => i.Label));
    }

    [Fact]
    public void The_editor_completes_an_object_read_from_a_host_objects_property()
    {
        LanguageService service = Host().Smolt.LanguageServiceFor("order.main.");

        Assert.Contains("sku", service.GetCompletions(1, 12).Items.Select(i => i.Label));
    }

    [Fact]
    public void A_record_property_is_read_only_to_scripts()
    {
        Assert.Contains(
            "'sku' is a read-only property of Line.",
            Error(Host(), "order.main.sku = \"x\"")
        );
    }
}
