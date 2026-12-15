using Smolt.Modules;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>.NET types a host adds, which scripts create, test with 'is' and match on.</summary>
public class HostTypeTests
{
    [Doc("Money off an order.")]
    public class Discount
    {
        public Discount(decimal percent)
            : this(percent, "") { }

        public Discount(decimal percent, string code)
        {
            Percent = percent;
            Code = code;
        }

        public decimal Percent { get; }
        public string Code { get; }

        [Doc("No discount at all.")]
        public static Discount None { get; } = new(0);

        public static int Created => 1;

        public static Discount Of(string code) => new(5, code);

        public decimal Apply(decimal total) => total - total * Percent / 100;

        public override string ToString() => $"{Percent}% {Code}".TrimEnd();
    }

    public sealed class SeasonalDiscount(decimal percent, string season)
        : Discount(percent, season);

    public abstract class Shape;

    public struct Point
    {
        public int X { get; set; }
    }

    private static SmoltRunner Host()
    {
        SmoltRunner runner = new();
        runner.Smolt.AddType<Discount>();
        runner.Smolt.AddType<SeasonalDiscount>("Seasonal");
        return runner;
    }

    private static string[] Output(SmoltRunner runner, string source)
    {
        RunResult result = runner.Run(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    [Fact]
    public void A_script_creates_a_host_type_picking_the_constructor_by_its_arguments()
    {
        Assert.Equal(
            ["10% SUMMER", "90", "5%", "Discount"],
            Output(
                Host(),
                """
                let d = Discount(10, "SUMMER")
                print(d)
                print(d.apply(100))
                print(Discount(5))
                print(type(d) == "object" ? "Discount" : type(d))
                """
            )
        );
    }

    [Fact]
    public void Static_members_are_read_through_the_type()
    {
        Assert.Equal(
            ["0%", "5% VIP", "1"],
            Output(
                Host(),
                """
                print(Discount.none)
                print(Discount.of("VIP"))
                print(Discount.created)
                """
            )
        );
    }

    [Fact]
    public void Is_tests_a_host_types_values_including_derived_ones()
    {
        Assert.Equal(
            ["true", "true", "true", "false", "false", "false"],
            Output(
                Host(),
                """
                print(Discount(1) is Discount)
                print(Seasonal(1, "winter") is Discount)
                print(Seasonal(1, "winter") is Seasonal)
                print(Discount(1) is Seasonal)
                print("text" is Discount)
                print(nil is Discount)
                """
            )
        );
    }

    [Fact]
    public void Is_tests_smolt_classes_and_their_subclasses()
    {
        Assert.Equal(
            ["true", "true", "false", "false", "true"],
            Output(
                new SmoltRunner(),
                """
                class Shape {}
                class Circle < Shape {}
                class Square < Shape {}
                let c = Circle()
                print(c is Circle)
                print(c is Shape)
                print(c is Square)
                print(3 is Shape)
                print(!(c is Square) and c is Shape)
                """
            )
        );
    }

    [Fact]
    public void Is_needs_a_class_on_its_right()
    {
        RunResult result = new SmoltRunner().Run(
            """
            let n = 3
            print(n is "number")
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("The right side of 'is' must be a class, not a string.", result.Errors);
        Assert.Contains("line 2", result.Errors);
    }

    [Fact]
    public void Is_is_a_keyword()
    {
        RunResult result = new SmoltRunner().Run("let is = 1");

        Assert.True(result.HasError);
    }

    [Fact]
    public void A_match_pattern_names_a_host_type()
    {
        Assert.Equal(
            ["seasonal winter", "plain 10", "text"],
            Output(
                Host(),
                """
                fun describe(x) {
                    return match (x) {
                        Seasonal s => "seasonal ${s.code}",
                        Discount d => "plain ${d.percent}",
                        _ => "text"
                    }
                }
                print(describe(Seasonal(1, "winter")))
                print(describe(Discount(10)))
                print(describe("x"))
                """
            )
        );
    }

    [Fact]
    public void Constructor_errors_say_what_was_wrong()
    {
        SmoltRunner runner = Host();
        runner.Smolt.AddType<Shape>();

        RunResult tooMany = runner.Run("Discount(1, \"a\", 3)");
        Assert.Contains("Expected 1 or 2 arguments but got 3.", tooMany.Errors);

        RunResult wrongType = runner.Run("Discount(\"ten\")");
        Assert.Contains(
            "Discount expects a number for percent but got a string.",
            wrongType.Errors
        );

        RunResult abstractType = runner.Run("Shape()");
        Assert.Contains(
            "Shape can't be created by a script: it has no public constructor.",
            abstractType.Errors
        );
    }

    [Fact]
    public void A_struct_can_be_made_with_no_arguments()
    {
        SmoltRunner runner = new();
        runner.Smolt.AddType<Point>();

        Assert.Equal(
            ["0", "true"],
            Output(
                runner,
                """
                let p = Point()
                print(p.x)
                print(p is Point)
                """
            )
        );
    }

    [Fact]
    public void Imported_files_see_host_types()
    {
        string folder = Directory.CreateTempSubdirectory("smolt-host-type").FullName;
        File.WriteAllText(
            Path.Combine(folder, "rules.smolt"),
            "fun summer() { return Discount(20, \"SUMMER\") }"
        );
        SmoltRunner runner = Host();
        runner.Smolt.BaseDirectory = folder;

        Assert.Equal(
            ["true"],
            Output(
                runner,
                """
                import "rules" as rules
                print(rules.summer() is Discount)
                """
            )
        );
    }

    [Fact]
    public void A_host_type_prints_and_helps()
    {
        string[] lines = Output(
            Host(),
            """
            print(Discount)
            print(type(Discount))
            help(Discount)
            print(dir(Discount))
            """
        );

        Assert.Equal("<class Discount>", lines[0]);
        Assert.Equal("class", lines[1]);
        Assert.Contains(lines, l => l.Contains("Discount(percent, code)"));
        Assert.Contains(lines, l => l.Contains("Discount.none"));
        Assert.Contains(lines, l => l.Contains("apply(total)"));
        Assert.Equal("[\"created\", \"none\", \"of\"]", lines[^1]);
    }

    [Fact]
    public void AddType_refuses_names_scripts_cannot_use()
    {
        SmoltLang smolt = new();

        Assert.Throws<ArgumentException>(() => smolt.AddType<Discount>("is"));
        Assert.Throws<ArgumentException>(() => smolt.AddType<List<int>>());
        Assert.Throws<ArgumentException>(() => smolt.AddType(typeof(List<>), "List"));
    }

    [Fact]
    public void A_hint_naming_a_host_type_is_checked_on_entry()
    {
        SmoltRunner runner = Host();
        Assert.Equal(
            ["90", "95", "nil"],
            Output(
                runner,
                """
                fun price(total, d: Discount) { return d == nil ? nil : d.apply(total) }
                print(price(100, Discount(10)))
                print(price(100, Seasonal(5, "winter")))
                print(price(100, nil))
                """
            )
        );

        RunResult wrong = runner.Run("price(100, \"ten\")");
        Assert.Contains("price(d: Discount) was given a string.", wrong.Errors);

        runner.Smolt.AddType<Point>();
        RunResult other = runner.Run("price(100, Point())");
        Assert.Contains("price(d: Discount) was given a Point.", other.Errors);
    }

    [Fact]
    public void The_editor_checks_a_hint_naming_a_host_type()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.AddType<Discount>();
        smolt.AddType<SeasonalDiscount>("Seasonal");
        smolt.AddType<Point>();
        LanguageService service = smolt.LanguageServiceFor(
            """
            fun price(total, d: Discount) { return d.apply(total) }
            price(100, Discount(10))
            price(100, Seasonal(5, "winter"))
            price(100, "ten")
            price(100, Point())
            """
        );

        Assert.Equal(
            ["price(d: Discount) is given a string.", "price(d: Discount) is given a Point."],
            service.GetNameDiagnostics().Select(d => d.Message)
        );
    }

    // ---- Tooling ----

    private static (LanguageService Service, int Line, int Column) At(string marked)
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.AddType<Discount>();
        int index = marked.IndexOf('|');
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        return (smolt.LanguageServiceFor(marked.Remove(index, 1)), line, column);
    }

    [Fact]
    public void Completion_offers_the_type_and_its_static_members()
    {
        var (service, line, column) = At("|");
        Assert.Contains(
            "Discount",
            service.GetCompletions(line, column).Items.Select(i => i.Label)
        );

        (service, line, column) = At("Discount.|");
        string[] members = service
            .GetCompletions(line, column)
            .Items.Select(i => i.Label)
            .ToArray();
        Assert.Contains("none", members);
        Assert.Contains("of", members);
    }

    [Fact]
    public void Completion_after_a_constructor_call_offers_the_instance_members()
    {
        var (service, line, column) = At("let d = Discount(10)\nd.|");

        string[] members = service
            .GetCompletions(line, column)
            .Items.Select(i => i.Label)
            .ToArray();
        Assert.Contains("apply", members);
        Assert.Contains("percent", members);
    }

    [Fact]
    public void Signature_help_shows_the_constructors()
    {
        var (service, line, column) = At("Discount(|");

        string[] signatures = service
            .GetSignatureHelp(line, column)!
            .Signatures.Select(s => s.Label)
            .ToArray();
        Assert.Equal(["Discount(percent)", "Discount(percent, code)"], signatures);
    }

    [Fact]
    public void Hover_shows_the_constructors()
    {
        var (service, line, column) = At("Disc|ount(10)");

        HoverInfo hover = service.GetHover(line, column)!;
        Assert.Contains("Discount(percent, code)", hover.Title);
        Assert.Equal("Money off an order.", hover.Documentation);
    }

    [Fact]
    public void Names_in_is_and_match_patterns_resolve()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.AddType<Discount>();
        LanguageService service = smolt.LanguageServiceFor(
            """
            let d = Discount(1)
            print(d is Discount)
            match (d) {
                Discount x => print(x)
            }
            """
        );

        Assert.Empty(service.GetNameDiagnostics());
        Assert.Empty(service.Analysis.Diagnostics);
    }
}
