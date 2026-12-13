using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>.NET enum values in scripts: values of their own kind, named through AddType.</summary>
public class EnumTests
{
    public enum Status
    {
        Pending,
        Shipped,
        Delivered,
    }

    public enum Colour
    {
        Red,
        Shipped,
    }

    [Flags]
    public enum Access
    {
        None = 0,
        Read = 1,
        Write = 2,
        Delete = 4,
    }

    public sealed class Order
    {
        public Status Status { get; set; } = Status.Shipped;
        public Access Access { get; set; } = Access.Read | Access.Write;

        public static string Describe(Status status) => $"status {status}";

        public void Ship(Status next) => Status = next;
    }

    private static SmoltRunner Host()
    {
        SmoltRunner runner = new();
        runner.Smolt.AddType<Status>();
        runner.Smolt.AddType<Colour>();
        runner.Smolt.AddType<Access>();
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
    public void An_enum_value_prints_its_name_and_compares_with_its_own_enum_only()
    {
        Assert.Equal(
            ["Shipped", "true", "false", "false", "false", "Shipped", "enum"],
            Output(
                Host(),
                """
                let order = Order()
                print(order.status)
                print(order.status == Status.Shipped)
                print(order.status == Status.Pending)
                print(order.status == Colour.Shipped)
                print(order.status == "Shipped")
                print(str(order.status))
                print(type(order.status))
                """
            )
        );
    }

    [Fact]
    public void An_enum_value_has_a_name_and_a_value()
    {
        Assert.Equal(
            ["Shipped 1", "Write 2"],
            Output(
                Host(),
                """
                print(Status.Shipped.name, Status.Shipped.value)
                print(Access.Write.name, Access.Write.value)
                """
            )
        );
    }

    [Fact]
    public void A_match_arm_can_name_an_enum_value()
    {
        Assert.Equal(
            ["on its way", "not yet"],
            Output(
                Host(),
                """
                fun label(s) {
                    return match (s) {
                        Status.Shipped => "on its way",
                        Status.Delivered => "here",
                        _ => "not yet"
                    }
                }
                print(label(Order().status))
                print(label(Status.Pending))
                """
            )
        );
    }

    [Fact]
    public void Values_lists_an_enums_values_and_parse_finds_one_by_name()
    {
        Assert.Equal(
            ["[Pending, Shipped, Delivered]", "Delivered", "nil", "3"],
            Output(
                Host(),
                """
                print(Status.values())
                print(Status.parse("delivered"))
                print(Status.parse("lost"))
                print(Status.values().count())
                """
            )
        );
    }

    [Fact]
    public void An_enum_value_goes_back_to_net_and_a_name_still_converts()
    {
        Assert.Equal(
            ["status Delivered", "status Pending", "Delivered"],
            Output(
                Host(),
                """
                print(Order.describe(Status.Delivered))
                print(Order.describe("Pending"))
                let order = Order()
                order.ship("delivered")
                print(order.status)
                """
            )
        );
    }

    [Fact]
    public void A_wrong_name_or_another_enums_value_is_an_error()
    {
        SmoltRunner runner = Host();

        Assert.Contains(
            "'Lost' isn't a Status: it is one of Pending, Shipped, Delivered.",
            runner.Run("Order.describe(\"Lost\")").Errors
        );
        Assert.Contains(
            "expects a Status for status but got",
            runner.Run("Order.describe(Colour.Red)").Errors
        );
        Assert.Contains(
            "Status is an enum: use one of its values, as Status.Pending.",
            runner.Run("Status()").Errors
        );
    }

    [Fact]
    public void Flags_enums_have_has()
    {
        Assert.Equal(
            ["Read, Write", "true", "false", "true"],
            Output(
                Host(),
                """
                let access = Order().access
                print(access)
                print(access.has(Access.Write))
                print(access.has(Access.Delete))
                print(access.has("read"))
                """
            )
        );

        Assert.Contains(
            "has is for flags enums, and Status isn't one.",
            Host().Run("Status.Pending.has(Status.Shipped)").Errors
        );
    }

    [Fact]
    public void Enum_values_work_as_keys_with_is_and_in_match()
    {
        Assert.Equal(
            ["2", "true", "false", "shipped"],
            Output(
                Host(),
                """
                let counts = { [Status.Shipped]: 2 }
                print(counts[Order().status])
                print(Status.Shipped is Status)
                print(Status.Shipped is Colour)
                print(match (Order().status) {
                    s if s == Status.Pending => "waiting",
                    s if s == Status.Shipped => "shipped",
                    _ => "done"
                })
                """
            )
        );
    }

    [Fact]
    public void An_enum_value_from_the_host_works_without_AddType()
    {
        SmoltRunner runner = new();
        runner.Smolt.SetGlobal("status", Status.Delivered);

        Assert.Equal(
            ["Delivered", "true"],
            Output(
                runner,
                """
                print(status)
                print(status == status)
                """
            )
        );
        Assert.Equal(Status.Delivered, runner.Smolt.GetGlobal<Status>("status"));
        Assert.Equal(Status.Delivered, runner.Smolt.GetGlobal("status"));
    }

    [Fact]
    public void Json_writes_an_enum_value_as_its_name()
    {
        Assert.Equal(
            ["{\"status\":\"Shipped\"}"],
            Output(Host(), "print(Json.stringify({ status: Status.Shipped }))")
        );
    }

    [Fact]
    public void Help_describes_an_enum()
    {
        string[] lines = Output(Host(), "help(Status)\nprint(Status)");

        Assert.Equal("enum Status (.NET Status)", lines[0]);
        Assert.Contains(lines, l => l.Contains("Status.Shipped"));
        Assert.Contains(lines, l => l.Contains("Status.values()"));
        Assert.Equal("<enum Status>", lines[^1]);
    }

    [Fact]
    public void Completion_offers_an_enums_values()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.AddType<Status>();
        LanguageService service = smolt.LanguageServiceFor("Status.");

        string[] labels = service.GetCompletions(1, 8).Items.Select(i => i.Label).ToArray();
        Assert.Contains("Shipped", labels);
        Assert.Contains("values", labels);
    }

    [Fact]
    public void The_editor_accepts_a_hint_naming_an_enum_and_checks_it()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.AddType<Status>();
        smolt.AddType<Colour>();
        LanguageService service = smolt.LanguageServiceFor(
            """
            fun label(s: Status) { return s.name }
            fun same(s: Status) { return label(s) }
            fun paint(c: Colour) { return label(c) }
            label(Status.Shipped)
            label("Shipped")
            """
        );

        Assert.Equal(
            ["label(s: Status) is given a Colour.", "label(s: Status) is given a string."],
            service.GetNameDiagnostics().Select(d => d.Message)
        );
    }

    [Fact]
    public void A_parameter_hinted_with_an_enum_completes_its_members()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.AddType<Access>();
        LanguageService service = smolt.LanguageServiceFor("fun f(a: Access) {\n    a.\n}");

        string[] labels = service.GetCompletions(2, 7).Items.Select(i => i.Label).ToArray();
        Assert.Contains("name", labels);
        Assert.Contains("value", labels);
        Assert.Contains("has", labels);
    }
}
