using System.Text.Json.Nodes;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>
/// Hints checked: the editor warns where a value's type is known not to fit a hint, and a function
/// checks its hinted parameters as it is entered.
/// </summary>
public class CheckedHintTests
{
    private const string Shapes = """
        class Shape {}
        class Circle < Shape { init(r: number) { self.r = r } }
        class Rect < Shape {}

        """;

    private static Diagnostic[] Warnings(string source)
    {
        LanguageService service = LanguageService.Create(source);
        Assert.Empty(service.Analysis.Diagnostics);
        return service.GetNameDiagnostics().ToArray();
    }

    private static string[] Messages(string source) =>
        Warnings(source).Select(d => d.Message).ToArray();

    // ---- Editor ----

    [Fact]
    public void A_literal_that_doesnt_fit_a_built_in_hint_is_a_warning()
    {
        Diagnostic warning = Assert.Single(
            Warnings("fun twice(n: number) { return n * 2 }\ntwice(\"two\")")
        );

        Assert.Equal("twice(n: number) is given a string.", warning.Message);
        Assert.True(warning.IsWarning);
        Assert.Equal((2, 7, 5), (warning.Line, warning.Column, warning.Length));
    }

    [Fact]
    public void Values_that_fit_are_not_warned_about()
    {
        Assert.Empty(
            Messages(
                Shapes
                    + """
                    fun f(a: number, b: string, c: boolean, d: list, e: set, g: map, h: function, i: any, j: Shape) {}
                    f(1, "a", true, [1], Set([1]), { a: 1 }, (x) => x, Circle, Circle(1))
                    f(1 + 2, "a" + 1, 1 < 2, [1] + 2, Set([1]) - Set([2]), Map(), f, "anything", Rect())
                    let k = Circle(2)
                    f(-1, "n=${1}", !true, "a,b".split(","), Set(), {}, str, nil, k)
                    """
            )
        );
    }

    [Fact]
    public void Nil_fits_every_hint()
    {
        Assert.Empty(Messages(Shapes + "fun f(n: number, s: Shape) {}\nf(nil, nil)"));
    }

    [Fact]
    public void A_subclass_fits_and_another_class_does_not()
    {
        Assert.Equal(
            ["area(c: Circle) is given a Rect."],
            Messages(Shapes + "fun area(c: Circle) { return 1 }\narea(Circle(1))\narea(Rect())")
        );
        Assert.Equal(
            ["sides(s: Shape) is given a number."],
            Messages(
                Shapes
                    + "fun sides(s: Shape) { return 0 }\nsides(Rect())\nsides(Circle(1))\nsides(4)"
            )
        );
    }

    [Fact]
    public void Unknown_types_are_never_warned_about()
    {
        Assert.Empty(
            Messages(
                """
                fun twice(n: number) { return n * 2 }
                fun anything(x) { return x }
                let changed = "a"
                changed = 1
                let read = input()
                twice(anything("a"))
                twice(changed)
                twice(read.count())
                twice(Json.parse("1"))
                twice(true ? 1 : "a")
                twice([1, "a"][0])
                fun later(x) { twice(x) }
                """
            )
        );
    }

    [Fact]
    public void Variables_hinted_parameters_and_function_results_are_followed()
    {
        Assert.Equal(
            [
                "twice(n: number) is given a string.",
                "twice(n: number) is given a string.",
                "twice(n: number) is given a string.",
                "twice(n: number) is given a string.",
                "twice(n: number) is given a list.",
            ],
            Messages(
                """
                fun twice(n: number) { return n * 2 }
                fun name(): string { return "Ada" }
                fun greeting() { return "hi" }
                let word = "two"
                fun pass(s: string) { twice(s) }
                twice(word)
                twice(name())
                twice(greeting())
                twice("a,b".split(","))
                """
            )
        );
    }

    [Fact]
    public void Constructors_methods_lambdas_and_pipes_are_checked()
    {
        Assert.Equal(
            [
                "Circle(r: number) is given a string.",
                "scale(by: number) is given a boolean.",
                "half(x: number) is given a string.",
                "twice(n: number) is given a string.",
            ],
            Messages(
                Shapes
                    + """
                    class Box { scale(by: number) { return by } }
                    let half = (x: number) => x / 2
                    fun twice(n: number) { return n * 2 }
                    Circle("big")
                    Box().scale(true)
                    half("a")
                    "a" |> twice
                    """
            )
        );
    }

    [Fact]
    public void Returns_and_hinted_lets_are_checked()
    {
        Diagnostic[] warnings = Warnings(
            Shapes
                + """
                fun area(): number { return "big" }
                fun ok(): Shape { return Circle(1) }
                fun maybe(): number { return nil }
                let count: number = "none"
                """
        );

        Assert.Equal(
            [
                "'area' is hinted to return number, but this is a string.",
                "'count' is hinted number, but is given a string.",
            ],
            warnings.Select(w => w.Message)
        );
        Assert.All(warnings, w => Assert.True(w.IsWarning));
        Assert.Equal((4, 29, 5), (warnings[0].Line, warnings[0].Column, warnings[0].Length));
    }

    [Fact]
    public void A_hint_from_another_file_is_checked()
    {
        string folder = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "smolt-checked-hints"));
        ImportedFiles imports = new(path =>
            path == Path.Combine(folder, "shapes.smolt")
                ? Shapes + "fun area(c: Circle) { return 1 }"
                : null
        );
        LanguageService service = LanguageService.Create(
            "import \"shapes.smolt\" as shapes\nshapes.area(shapes.Circle(1))\nshapes.area(shapes.Rect())\nshapes.area(\"c\")",
            Path.Combine(folder, "main.smolt"),
            imports
        );

        Assert.Equal(
            ["area(c: Circle) is given a Rect.", "area(c: Circle) is given a string."],
            service.GetNameDiagnostics().Select(d => d.Message)
        );
    }

    [Fact]
    public async Task The_language_server_sends_hint_problems_as_warnings()
    {
        LanguageServerTests.Client client = await new LanguageServerTests.Client().Initialized();

        await client.Open("fun twice(n: number) { return n * 2 }\ntwice(\"two\")");

        JsonNode problem = Assert.Single(client.LastDiagnostics())!;
        Assert.Equal("twice(n: number) is given a string.", problem["message"]!.GetValue<string>());
        Assert.Equal(2, problem["severity"]!.GetValue<int>());
    }

    // ---- Host types ----

    public sealed class Order(decimal total)
    {
        public decimal Total { get; } = total;
    }

    private static SmoltLang Host()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.SetGlobal("order", new Order(10));
        smolt.SetGlobal("makeOrder", (decimal total) => new Order(total));
        return smolt;
    }

    [Fact]
    public void A_hint_can_name_the_type_of_a_host_object()
    {
        LanguageService service = Host()
            .LanguageServiceFor(
                """
                fun discount(o: Order): number { return o.total * 0.1 }
                discount(order)
                discount(makeOrder(5))
                discount("big")
                fun twice(n: number) { return n * 2 }
                twice(order)
                """
            );

        Assert.Equal(
            ["discount(o: Order) is given a string.", "twice(n: number) is given an Order."],
            service.GetNameDiagnostics().Select(d => d.Message)
        );
        Assert.Contains("total", service.GetCompletions(1, 43).Items.Select(i => i.Label));
    }

    [Fact]
    public void A_host_type_hint_runs()
    {
        StringWriter output = new();
        SmoltLang smolt = new(output, new StringWriter());
        smolt.SetGlobal("order", new Order(10));

        smolt.Run("fun discount(o: Order) { return o.total * 0.1 }\nprint(discount(order))");

        Assert.False(smolt.HasError, string.Join("\n", smolt.Diagnostics.Select(d => d.Message)));
        Assert.Equal("1", output.ToString().Trim());
    }

    // ---- Run time ----

    [Fact]
    public void A_parameter_that_doesnt_fit_its_hint_is_an_error_on_entry()
    {
        RunResult result = SmoltRunner.RunOnce(
            Shapes
                + """
                fun discount(order: Circle, rate: number) { print("ran"); return rate }
                print(discount(Circle(1), 0.5))
                print(discount(nil, nil))
                discount("order", 1)
                """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Equal(["ran", "0.5", "ran", "nil"], result.Output);
        Assert.Contains("discount(order: Circle) was given a string.", result.Errors);
        Assert.Contains("[line 7]", result.Errors);
    }

    [Theory]
    [InlineData("fun f(x: number) {}\nf(\"a\")", "f(x: number) was given a string.")]
    [InlineData("fun f(x: string) {}\nf(1)", "f(x: string) was given a number.")]
    [InlineData("fun f(x: boolean) {}\nf(0)", "f(x: boolean) was given a number.")]
    [InlineData("fun f(x: list) {}\nf({})", "f(x: list) was given a map.")]
    [InlineData("fun f(x: map) {}\nf([])", "f(x: map) was given a list.")]
    [InlineData("fun f(x: set) {}\nf([])", "f(x: set) was given a list.")]
    [InlineData("fun f(x: function) {}\nf(1)", "f(x: function) was given a number.")]
    [InlineData("class A {}\nclass B {}\nfun f(x: A) {}\nf(B())", "f(x: A) was given a B.")]
    [InlineData("class A {}\nfun f(x: A) {}\nf(A)", "f(x: A) was given a class.")]
    [InlineData("let f = (x: number) => x\nf(\"a\")", "lambda(x: number) was given a string.")]
    [InlineData("class A { m(x: number) {} }\nA().m(\"a\")", "m(x: number) was given a string.")]
    [InlineData("fun f(a, x: number = \"z\") {}\nf(1)", "f(x: number) was given a string.")]
    public void Each_kind_of_hint_is_checked(string source, string error)
    {
        RunResult result = SmoltRunner.RunOnce(source);

        Assert.True(result.HasRuntimeError, string.Join(",", result.Output));
        Assert.Contains(error, result.Errors);
    }

    [Fact]
    public void Values_that_fit_their_hints_run()
    {
        RunResult result = SmoltRunner.RunOnce(
            Shapes
                + """
                fun f(a: number, b: string, c: boolean, d: list, e: set, g: map, h: function, i: any, j: Shape, ...rest: number) { return "ok" }
                print(f(1.5, "a", false, [], Set(), {}, str, "anything", Circle(1), "rest isn't checked"))
                print(f(1, "a", true, [1], Set([1]), { a: 1 }, Circle, nil, Rect()))
                """
        );

        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        Assert.Equal(["ok", "ok"], result.Output);
    }

    [Fact]
    public void A_hint_that_names_nothing_or_no_type_is_not_checked()
    {
        RunResult result = SmoltRunner.RunOnce(
            "let size = 1\nfun f(a: Missing, b: size) { return a + b }\nprint(f(1, 2))"
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["3"], result.Output);
    }

    [Fact]
    public void A_hint_naming_a_class_in_a_module_is_checked()
    {
        string folder = Directory.CreateTempSubdirectory("smolt-hints").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "shapes.smolt"), Shapes);
            File.WriteAllText(
                Path.Combine(folder, "main.smolt"),
                "import \"shapes.smolt\" as shapes\nfun f(c: shapes.Circle) { return 1 }\nprint(f(shapes.Circle(1)))\nf(shapes.Rect())"
            );
            SmoltRunner runner = new();
            runner.Smolt.BaseDirectory = folder;

            RunResult result = runner.Run(File.ReadAllText(Path.Combine(folder, "main.smolt")));

            Assert.Equal(["1"], result.Output);
            Assert.Contains("f(c: shapes.Circle) was given a Rect.", result.Errors);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void A_host_can_turn_the_check_off()
    {
        SmoltRunner runner = new();
        runner.Smolt.CheckHints = false;

        RunResult result = runner.Run(
            "fun same(n: number) { return n }\nprint(same(\"not a number\"))"
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["not a number"], result.Output);
    }

    [Fact]
    public void A_caught_hint_error_is_an_ordinary_error()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun f(n: number) { return n }
            try { f("a") } catch (e) { print(e) }
            """
        );

        Assert.Equal(["f(n: number) was given a string."], result.Output);
    }
}
