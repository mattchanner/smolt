using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Inlay hints: inferred types after 'let' names, and parameter names before literal arguments.</summary>
public class InlayHintTests
{
    /// <summary>The source with each hint written in where it shows, as ⟨label⟩.</summary>
    private static string Shown(string source, int startLine = 1, int endLine = int.MaxValue)
    {
        string[] lines = source.Split('\n');
        foreach (
            InlayHint hint in LanguageService
                .Create(source)
                .GetInlayHints(startLine, endLine)
                .OrderByDescending(h => h.Line)
                .ThenByDescending(h => h.Column)
        )
        {
            string line = lines[hint.Line - 1];
            lines[hint.Line - 1] = line.Insert(hint.Column - 1, $"⟨{hint.Label}⟩");
        }

        return string.Join('\n', lines);
    }

    [Fact]
    public void A_let_shows_the_type_it_was_inferred_to_hold()
    {
        Assert.Equal(
            "fun area(w, h) { return w * h; }\nlet a⟨: number⟩ = area(2, 3);\nlet words⟨: list⟩ = \"a b\".split(\" \");",
            Shown(
                    "fun area(w, h) { return w * h; }\nlet a = area(2, 3);\nlet words = \"a b\".split(\" \");"
                )
                .Replace("⟨w: ⟩", "")
                .Replace("⟨h: ⟩", "")
                .Replace("⟨separator: ⟩", "")
        );
    }

    [Fact]
    public void An_instance_shows_its_class()
    {
        Assert.Equal(
            "class Point {}\nfun origin() { return Point(); }\nlet p⟨: Point⟩ = origin();",
            Shown("class Point {}\nfun origin() { return Point(); }\nlet p = origin();")
        );
    }

    [Fact]
    public void Obvious_and_unknown_types_show_nothing()
    {
        const string source =
            "class Point {}\nlet n = 1;\nlet s = \"x ${n}\";\nlet xs = [1];\nlet m = { a: 1 };\n"
            + "let p = Point();\nlet f = (x) => x;\nlet u = f(1);\nlet t: number = n + 1;";
        Assert.Equal(source, Shown(source).Replace("⟨x: ⟩", ""));
    }

    [Fact]
    public void Locals_in_functions_get_hints_too()
    {
        Assert.Equal(
            "fun f() {\n    let total⟨: number⟩ = 2 * 3;\n}",
            Shown("fun f() {\n    let total = 2 * 3;\n}")
        );
    }

    [Fact]
    public void Literal_arguments_show_their_parameter_names()
    {
        Assert.Equal(
            "fun move(left, top, fast = false) {}\nmove(⟨left: ⟩1, ⟨top: ⟩-2, ⟨fast: ⟩true);",
            Shown("fun move(left, top, fast = false) {}\nmove(1, -2, true);")
        );
    }

    [Fact]
    public void Arguments_that_arent_literals_show_nothing()
    {
        const string source = "fun move(left, top) {}\nlet a⟨: number⟩ = 1 + 1;\nmove(a, a + 1);";
        Assert.Equal(source, Shown(source.Replace("⟨: number⟩", "")));
    }

    [Fact]
    public void Constructors_methods_and_built_ins_name_their_parameters()
    {
        Assert.Equal(
            "class Box { init(width, height) {} grow(by, times) {} }\nlet b = Box(⟨width: ⟩3, ⟨height: ⟩4);\nb.grow(⟨by: ⟩2, ⟨times: ⟩1);\n"
                + "let s = \"abc\";\ns.substring(⟨start: ⟩1);",
            Shown(
                "class Box { init(width, height) {} grow(by, times) {} }\nlet b = Box(3, 4);\nb.grow(2, 1);\nlet s = \"abc\";\ns.substring(1);"
            )
        );
    }

    [Fact]
    public void One_parameter_calls_and_one_letter_names_show_nothing()
    {
        const string source =
            "fun double(amount) {}\nlet a⟨: number⟩ = Math.max(1, 2);\ndouble(3);\n[1].join(\", \");";
        Assert.Equal(source, Shown(source.Replace("⟨: number⟩", "")));
    }

    [Fact]
    public void A_piped_value_is_the_first_argument()
    {
        Assert.Equal(
            "fun scale(x, by) {}\n2 |> scale(⟨by: ⟩10);",
            Shown("fun scale(x, by) {}\n2 |> scale(10);")
        );
    }

    [Fact]
    public void Rest_parameters_and_spreads_stop_the_names()
    {
        const string source = "fun log(level, ...parts) {}\nlog(1, \"a\", \"b\");\nlog(...[1], 2);";
        Assert.Equal(
            "fun log(level, ...parts) {}\nlog(⟨level: ⟩1, \"a\", \"b\");\nlog(...[1], 2);",
            Shown(source)
        );
    }

    [Fact]
    public void Declarations_and_control_parentheses_arent_calls()
    {
        const string source = "fun f(a) {\n    if (true) {}\n    while (false) {}\n}";
        Assert.Equal(source, Shown(source));
    }

    [Fact]
    public void Only_hints_in_the_lines_asked_for_are_given()
    {
        Assert.Equal(
            "let a = 1 + 1;\nlet b⟨: number⟩ = 2 + 2;",
            Shown("let a = 1 + 1;\nlet b = 2 + 2;", startLine: 2, endLine: 2)
        );
    }

    [Fact]
    public void Bitwise_results_are_numbers()
    {
        Assert.Equal(
            "fun f(x) { return x; }\nlet a⟨: number⟩ = f(1) & 0xff;\nlet b⟨: number⟩ = ~f(1);",
            Shown("fun f(x) { return x; }\nlet a = f(1) & 0xff;\nlet b = ~f(1);")
                .Replace("⟨x: ⟩", "")
        );
    }
}
