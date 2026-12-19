using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>"f(x, timeout: 5)": arguments given by the name of their parameter.</summary>
public class NamedArgumentTests
{
    private const string Fetch = """
        fun fetch(url, timeout = 30, retries = 3) {
            return "${url} ${timeout} ${retries}"
        }

        """;

    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.Equal("", result.Errors);
        return result.Output;
    }

    private static string ErrorOf(string source)
    {
        return SmoltRunner.RunOnce(source).Errors;
    }

    [Fact]
    public void A_named_argument_skips_the_defaults_before_it()
    {
        Assert.Equal(
            ["a 30 5", "b 1 3"],
            Run(Fetch + "print(fetch(\"a\", retries: 5))\nprint(fetch(url: \"b\", timeout: 1))")
        );
    }

    [Fact]
    public void A_piped_value_is_the_first_argument()
    {
        Assert.Equal(["c 30 0"], Run(Fetch + "print(\"c\" |> fetch(retries: 0))"));
    }

    [Fact]
    public void Classes_methods_data_classes_and_lambdas_take_them()
    {
        string[] output = Run(
            """
            class Box {
                init(w, h = 1) {
                    self.w = w
                    self.h = h
                }
                area(scale = 1) {
                    return self.w * self.h * scale
                }
            }
            print(Box(h: 3, w: 2).area(scale: 10))
            data class Line(product: string, qty = 1)
            print(Line(qty: 4, product: "tea"))
            let add = (a, b = 10) => a + b
            print(add(1, b: 2))
            """
        );

        Assert.Equal(["60", "Line(product: \"tea\", qty: 4)", "3"], output);
    }

    [Fact]
    public void Arguments_are_evaluated_in_the_order_written()
    {
        string[] output = Run(
            """
            fun f(a, b) {
                return a - b
            }
            fun say(x) {
                print(x)
                return x
            }
            print(f(b: say(1), a: say(5)))
            """
        );

        Assert.Equal(["1", "5", "4"], output);
    }

    [Fact]
    public void A_default_can_use_an_earlier_parameter_given_by_name()
    {
        Assert.Equal(
            ["3 6"],
            Run("fun f(a, b = a * 2) {\n    return \"${a} ${b}\"\n}\nprint(f(a: 3))")
        );
    }

    [Theory]
    [InlineData("f(1, c: 2)", "f has no parameter named 'c'.")]
    [InlineData("f(b: 2)", "f was given no argument for 'a'.")]
    [InlineData("f(1, a: 2)", "'a' is given more than once.")]
    [InlineData("f(1, 2, 3, b: 4)", "Expected at most 2 arguments")]
    public void Mistakes_are_runtime_errors(string call, string message)
    {
        Assert.Contains(message, ErrorOf("fun f(a, b = 0) {\n    return a\n}\n" + call));
    }

    [Fact]
    public void Built_in_functions_dont_take_them()
    {
        Assert.Contains("print can't take named arguments", ErrorOf("print(x: 1)"));
    }

    public sealed class Spawner
    {
        public string Spawn(string kind, int count = 1, string near = "door") =>
            $"{count} {kind} near {near}";

        public string Spawn(string kind, int x, int y) => $"{kind} at {x},{y}";
    }

    public sealed record Monster(string Kind, int Hp = 5, int Attack = 1);

    private static (string Output, string Errors) Host(string source)
    {
        StringWriter output = new(),
            errors = new();
        SmoltLang smolt = new(output, errors);
        smolt.SetGlobal("world", new Spawner());
        smolt.SetGlobal("fetch", (string url, int timeout = 30, int retries = 3) =>
            $"{url} {timeout} {retries}"
        );
        smolt.AddType<Monster>();
        smolt.Run(source);
        return (output.ToString().ReplaceLineEndings("\n").TrimEnd(), errors.ToString());
    }

    [Theory]
    [InlineData("print(world.spawn(\"rat\", near: \"stairs\"))", "1 rat near stairs")]
    [InlineData("print(world.spawn(\"rat\", count: 3))", "3 rat near door")]
    [InlineData("print(world.spawn(kind: \"rat\", y: 2, x: 1))", "rat at 1,2")]
    [InlineData("print(fetch(\"a\", retries: 5))", "a 30 5")]
    [InlineData("print(Monster(\"orc\", attack: 3))", "Monster { Kind = orc, Hp = 5, Attack = 3 }")]
    public void Host_methods_functions_and_constructors_take_them(string source, string expected)
    {
        (string output, string errors) = Host(source);

        Assert.Equal("", errors);
        Assert.Equal(expected, output);
    }

    [Theory]
    [InlineData("world.spawn(\"rat\", nera: \"x\")", "spawn has no parameter named 'nera'.")]
    [InlineData("world.spawn(\"rat\", kind: \"x\")", "'kind' is given more than once.")]
    [InlineData("fetch(timeout: 1)", "fetch was given no argument for 'url'.")]
    [InlineData("fetch(\"a\", timeout: 1, timeout: 2)", "'timeout' is given more than once.")]
    public void Mistakes_with_host_methods_are_runtime_errors(string source, string message)
    {
        Assert.Contains(message, Host(source).Errors);
    }

    [Fact]
    public void The_editor_reports_nothing_for_named_arguments_to_host_methods()
    {
        SmoltLang smolt = new(TextWriter.Null, TextWriter.Null);
        smolt.SetGlobal("world", new Spawner());
        smolt.AddType<Monster>();
        LanguageService service = smolt.LanguageServiceFor(
            "world.spawn(\"rat\", near: \"stairs\")\nlet m = Monster(\"orc\", attack: 3)"
        );

        Assert.Empty(service.Analysis.Diagnostics);
        Assert.Empty(service.GetNameDiagnostics());
    }

    [Fact]
    public void A_positional_argument_after_a_named_one_is_a_syntax_error()
    {
        Assert.Contains(
            "A named argument can only be followed by other named ones.",
            ErrorOf("fun f(a, b) {\n    return a\n}\nf(a: 1, 2)")
        );
    }

    [Fact]
    public void The_editor_checks_a_named_arguments_hint_and_name()
    {
        LanguageService service = LanguageService.Create(
            "fun f(a, count: number = 0) {\n    return a\n}\nf(1, count: \"x\")\nf(1, cuont: 2)"
        );

        Assert.Empty(service.Analysis.Diagnostics);
        List<string> problems = service.GetNameDiagnostics().Select(d => d.Message).ToList();
        Assert.Contains("f(count: number) is given a string.", problems);
        Assert.Contains("f has no parameter named 'cuont'.", problems);
        Assert.Equal(2, problems.Count);
    }

    [Fact]
    public void Signature_help_shows_the_named_parameter()
    {
        LanguageService service = LanguageService.Create(Fetch + "fetch(\"a\", retries: ");

        SignatureHelp? help = service.GetSignatureHelp(5, 21);

        Assert.NotNull(help);
        Assert.Equal(2, help.ActiveParameter);
    }
}
