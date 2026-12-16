using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>"fun area(r: number): number" and "let names: list": hints the editor uses; see CheckedHintTests for checking.</summary>
public class TypeHintTests
{
    private const string Shapes = """
        class Circle {
          init(r) { self.r = r }
          area() { return 3 * self.r ^ 2 }
        }

        """;

    private static (LanguageService Service, int Line, int Column) At(string marked)
    {
        marked = marked.Replace("\r\n", "\n");
        int index = marked.IndexOf('|');
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        return (LanguageService.Create(marked.Remove(index, 1)), line, column);
    }

    private static string[] Members(string marked)
    {
        var (service, line, column) = At(marked);
        return service.GetCompletions(line, column).Items.Select(i => i.Label).ToArray();
    }

    private static string? Hover(string marked)
    {
        var (service, line, column) = At(marked);
        return service.GetHover(line, column)?.Title;
    }

    private static string[] Problems(string source) =>
        LanguageService.Create(source).GetNameDiagnostics().Select(d => d.Message).ToArray();

    [Fact]
    public void Hinted_scripts_run_as_without_hints_when_values_fit()
    {
        RunResult result = SmoltRunner.RunOnce(
            Shapes
                + """
                fun area(c: Circle, scale: number = 1): number { return c.area() * scale }
                let names: list = ["a"]
                let twice = (x: number) => x * 2
                let label = lambda (s: string): string { return s.upper() }
                fun join(sep: string, ...parts: list) { return parts.join(sep) }
                fun same(n: number) { return n }
                print(area(Circle(1), 2))
                print(twice(names.count))
                print(label("a"))
                print(join("-", 1, 2))
                print(same(nil))
                """
        );

        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        Assert.Equal(["6", "2", "A", "1-2", "nil"], result.Output);
    }

    [Fact]
    public void Help_shows_the_hints()
    {
        RunResult result = SmoltRunner.RunOnce(
            Shapes
                + """
                fun area(c: Circle, scale: number = 1): number { return c.area() * scale }
                help(area)
                """
        );
        Assert.Equal("area(c: Circle, scale: number = 1): number", result.Output[0]);
    }

    [Fact]
    public void A_hinted_parameter_or_variable_has_that_type()
    {
        Assert.Contains("upper", Members("fun f(s: string) { s.| }"));
        Assert.Contains("fixed", Members("fun f(n: number) { n.| }"));
        Assert.Contains("area", Members(Shapes + "fun f(c: Circle) { c.| }"));
        Assert.Contains("add", Members("let names: list = nil\nnames.|"));
        Assert.Contains("area", Members(Shapes + "let shout = (c: Circle) => c.|"));
    }

    [Fact]
    public void A_return_hint_types_the_call()
    {
        Assert.Contains("area", Members(Shapes + "fun load(): Circle { return nil }\nload().|"));
        Assert.Contains("upper", Members("fun name(): string { return nil }\nname().|"));
    }

    [Fact]
    public void Hover_and_signature_help_show_the_hints()
    {
        Assert.Equal("parameter r: number", Hover("fun area(r: number) { return |r }"));
        Assert.Equal("let names: list", Hover("let na|mes: list = []"));
        Assert.Equal(
            "fun area(r: number, scale: number = 1): number",
            Hover("fun ar|ea(r: number, scale: number = 1): number { return r }")
        );

        var (service, line, column) = At("fun area(r: number): number { return r }\narea(|");
        Assert.Equal(
            "area(r: number): number",
            service.GetSignatureHelp(line, column)?.Signatures.Single().Label
        );
    }

    [Fact]
    public void Problems_lists_hints_that_name_no_class()
    {
        Assert.Empty(
            Problems(
                Shapes
                    + "fun f(a: number, b: string, c: boolean, d: list, e: set, g: map, h: function, i: any, j: Circle) {}"
            )
        );
        Assert.Equal(["'Sqare' isn't declared anywhere."], Problems("fun f(s: Sqare) {}"));
        Assert.Equal(
            [
                "'size' isn't a type: use number, string, boolean, list, set, map, function, generator, any or a class.",
            ],
            Problems("let size = 1\nlet x: size = 2")
        );
    }

    [Fact]
    public void A_class_hint_follows_the_class()
    {
        var (service, line, column) = At(
            Shapes.Replace("class Circle", "class Cir|cle")
                + "fun f(c: Circle): Circle { return c }"
        );
        RenameResult result = service.Rename(line, column, "Round");
        Assert.Null(result.Error);
        Assert.Equal(3, result.Locations.Count);
    }

    [Fact]
    public void A_hint_can_name_a_class_in_a_module()
    {
        string folder = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "smolt-hints"));
        ImportedFiles imports = new(path =>
            path == Path.Combine(folder, "shapes.smolt") ? Shapes : null
        );
        LanguageService service = LanguageService.Create(
            "import \"shapes.smolt\" as shapes\nfun f(c: shapes.Circle) { c. }",
            Path.Combine(folder, "main.smolt"),
            imports
        );

        Assert.Contains("area", service.GetCompletions(2, 29).Items.Select(i => i.Label));
        Assert.Empty(service.GetNameDiagnostics());
    }

    [Fact]
    public void A_colon_without_a_type_is_a_syntax_error()
    {
        RunResult result = SmoltRunner.RunOnce("fun f(a:) {}");
        Assert.True(result.HasError);
        Assert.Contains(
            "Expect a type after ':', such as number, string or a class name.",
            result.Errors
        );
    }

    [Fact]
    public void An_arrow_function_may_hint_what_it_returns()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let double = (x: number): number => x * 2
            let shout = (s): string | nil => {
                return s?.upper()
            }
            print(double(4), shout("a"), shout(nil))
            """
        );

        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        Assert.Equal(["8 A nil"], result.Output);
    }

    [Fact]
    public void A_colon_after_a_grouping_in_a_ternary_is_still_the_ternarys()
    {
        RunResult result = SmoltRunner.RunOnce(
            "let a = 1\nlet f = false ? (a) : (b) => b + 1\nprint(f(1), true ? (a) : 2)"
        );

        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        Assert.Equal(["2 1"], result.Output);
    }

    [Fact]
    public void An_arrows_return_hint_types_what_it_gives()
    {
        Assert.Contains("upper", Members("let name = (id): string => lookup(id)\nname(1).|"));
    }
}
