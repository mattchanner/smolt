using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>
/// Data classes ("data class Line(product, qty)") and union type hints ("number | string").
/// </summary>
public class DataClassTests
{
    private const string Line = """
        data class Line(product: string, qty: number, price = 0) {
            total { return self.qty * self.price }
        }

        """;

    private static string[] Output(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private static string Error(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.True(result.HasError || result.HasRuntimeError, "expected an error");
        return result.Errors;
    }

    private static (LanguageService Service, int Line, int Column) At(string marked)
    {
        marked = marked.Replace("\r\n", "\n");
        // "@@" marks the caret, as "|" is a union's bar.
        int index = marked.IndexOf("@@", StringComparison.Ordinal);
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        return (LanguageService.Create(marked.Remove(index, 2)), line, column);
    }

    private static string[] Warnings(string source)
    {
        LanguageService service = LanguageService.Create(source);
        Assert.Empty(service.Analysis.Diagnostics);
        return service.GetNameDiagnostics().Select(d => d.Message).ToArray();
    }

    // ---- Data classes ----

    [Fact]
    public void A_data_class_is_made_from_its_fields_and_prints_them()
    {
        Assert.Equal(
            [
                "Line(product: \"tea\", qty: 2, price: 1.5) 3",
                "Line(product: \"cup\", qty: 1, price: 0)",
            ],
            Output(
                Line
                    + "print(Line(\"tea\", 2, 1.5), Line(\"tea\", 2, 1.5).total)\nprint(Line(\"cup\", 1))"
            )
        );
    }

    [Fact]
    public void A_data_class_needs_no_body()
    {
        Assert.Equal(
            ["Point(x: 1, y: 2) 1"],
            Output("data class Point(x, y)\nlet p = Point(1, 2)\nprint(p, p.x)")
        );
    }

    [Fact]
    public void Data_class_instances_are_equal_when_their_fields_are()
    {
        Assert.Equal(
            ["true", "false", "false", "2"],
            Output(
                """
                data class Point(x, y)
                data class Other(x, y)
                print(Point(1, [2]) == Point(1, [2]))
                print(Point(1, 2) == Point(1, 3))
                print(Point(1, 2) == Other(1, 2))
                print(Set([Point(1, 2), Point(1, 2), Point(2, 1)]).count)
                """
            )
        );
    }

    [Fact]
    public void A_data_class_can_still_define_its_own_equals_hash_and_toString()
    {
        Assert.Equal(
            ["true", "<1>"],
            Output(
                """
                data class Id(n, note) {
                    equals(other) { return self.n == other.n }
                    hash() { return self.n }
                    toString() { return "<${self.n}>" }
                }
                print(Id(1, "a") == Id(1, "b"))
                print(Id(1, "a"))
                """
            )
        );
    }

    [Fact]
    public void A_data_class_instance_cant_be_changed()
    {
        Assert.Contains(
            "Line is a data class, so its fields can't change; make a changed copy with .with({ qty: value }).",
            Error(Line + "let l = Line(\"tea\", 2)\nl.qty = 3")
        );
        Assert.Contains("data class", Error(Line + "let l = Line(\"tea\", 2)\nl.qty++"));
        Assert.Contains("data class", Error(Line + "let l = Line(\"tea\", 2)\nl.extra = 1"));
    }

    [Fact]
    public void With_makes_a_changed_copy()
    {
        Assert.Equal(
            ["Line(product: \"tea\", qty: 5, price: 1) Line(product: \"tea\", qty: 2, price: 1)"],
            Output(Line + "let a = Line(\"tea\", 2, 1)\nlet b = a.with({ qty: 5 })\nprint(b, a)")
        );
    }

    [Fact]
    public void With_checks_the_names_and_the_hints()
    {
        Assert.Contains(
            "Line has no field \"nope\"; its fields are product, qty, price.",
            Error(Line + "Line(\"tea\", 2).with({ nope: 1 })")
        );
        Assert.Contains(
            "Line(qty: number) was given a string.",
            Error(Line + "Line(\"tea\", 2).with({ qty: \"many\" })")
        );
        Assert.Contains("with() takes a map", Error(Line + "Line(\"tea\", 2).with(3)"));
    }

    [Fact]
    public void A_data_class_checks_its_arguments_as_init_does()
    {
        Assert.Contains("Expected 2 to 3 arguments but got 1.", Error(Line + "Line(\"tea\")"));
        Assert.Contains("Line(product: string) was given a number.", Error(Line + "Line(1, 2)"));
    }

    [Theory]
    [InlineData(
        "data class A(x) {\n    init() {}\n}",
        "A data class's init is made from its fields"
    )]
    [InlineData("data class A(x) {\n    y = 1\n}", "A data class's fields go in the brackets")]
    [InlineData("data class A(x) {\n    set x(v) {}\n}", "A data class can't have setters")]
    [InlineData("data class A(x, x)", "The data class already has a field 'x'.")]
    [InlineData("data class A(...xs)", "can't be a '...' parameter")]
    [InlineData(
        "class B {}\ndata class A(x) < B {}",
        "A data class can't inherit from another class."
    )]
    [InlineData("data class A(x) oops", "Expect '{' before class body.")]
    public void Data_class_mistakes_are_syntax_errors(string source, string message)
    {
        Assert.Contains(message, Error(source));
    }

    [Fact]
    public void No_class_can_inherit_from_a_data_class()
    {
        Assert.Contains(
            "A is a data class, so no class can inherit from it.",
            Error("data class A(x)\nclass B < A {}")
        );
    }

    [Fact]
    public void Data_is_still_an_ordinary_name()
    {
        Assert.Equal(
            ["3", "4"],
            Output("let data = 3\nprint(data)\nfun f(data) { return data }\nprint(f(4))")
        );
    }

    [Fact]
    public void Match_takes_a_data_class_apart_by_its_fields()
    {
        Assert.Equal(
            ["origin", "x axis 3", "line 1,2 to 3,4", "high Point(x: 1, y: 20)", "other"],
            Output(
                """
                data class Point(x, y)
                data class Segment(from: Point, to: Point)
                fun describe(v) {
                    return match (v) {
                        Point(0, 0) => "origin",
                        Point(x, 0) => "x axis ${x}",
                        Segment(Point(a, b), Point(c, d)) => "line ${a},${b} to ${c},${d}",
                        Point(_, y) p if y > 10 => "high ${p}",
                        _ => "other"
                    }
                }
                print(describe(Point(0, 0)))
                print(describe(Point(3, 0)))
                print(describe(Segment(Point(1, 2), Point(3, 4))))
                print(describe(Point(1, 20)))
                print(describe(Point(1, 2)))
                """
            )
        );
    }

    [Fact]
    public void A_fields_pattern_must_give_every_field_of_a_data_class()
    {
        Assert.Contains(
            "Point has 2 fields (x, y), but the pattern gives 1.",
            Error("data class Point(x, y)\nmatch (Point(1, 2)) { Point(a) => print(a) }")
        );
        Assert.Contains(
            "'Plain(...)' matches the fields of a data class, and Plain isn't one",
            Error("class Plain {}\nmatch (Plain()) { Plain(a) => print(a) }")
        );
    }

    [Fact]
    public void A_fields_pattern_works_in_let_and_for()
    {
        Assert.Equal(
            ["1 2", "a 1", "b 2"],
            Output(
                """
                data class Pair(key, value)
                let Pair(k, v) = Pair(1, 2)
                print(k, v)
                for (let Pair(name, n) in [Pair("a", 1), Pair("b", 2)]) print(name, n)
                """
            )
        );
    }

    // ---- Data class tooling ----

    [Fact]
    public void Hover_on_a_data_class_shows_its_fields()
    {
        var (service, line, column) = At(Line + "let l = Li@@ne(\"tea\", 2)");
        Assert.Contains(
            "data class Line(product: string, qty: number, price = 0)",
            service.GetHover(line, column)!.Title
        );
    }

    [Fact]
    public void Hover_on_data_explains_it()
    {
        var (service, line, column) = At("da@@ta class P(x)");
        Assert.Equal("data", service.GetHover(line, column)!.Title);
    }

    [Fact]
    public void An_instance_completes_its_fields_getters_and_with()
    {
        var (service, line, column) = At(Line + "let l = Line(\"tea\", 2)\nl.@@");
        string[] labels = service.GetCompletions(line, column).Items.Select(i => i.Label).ToArray();
        Assert.Equal(["price", "product", "qty", "total", "with"], labels);
    }

    [Fact]
    public void A_field_types_by_its_hint_and_with_returns_the_class()
    {
        var (service, line, column) = At(
            Line + "let l = Line(\"tea\", 2).with({ qty: 3 })\nl.product.@@"
        );
        Assert.Contains("upper", service.GetCompletions(line, column).Items.Select(i => i.Label));
    }

    [Fact]
    public void Signature_help_shows_the_fields()
    {
        var (service, line, column) = At(Line + "Line(@@");
        SignatureHelp help = service.GetSignatureHelp(line, column)!;
        Assert.Contains("product: string", help.Signatures[0].Label);
    }

    [Fact]
    public void Go_to_definition_on_a_field_finds_it_in_the_header()
    {
        var (service, line, column) = At(Line + "let l = Line(\"tea\", 2)\nprint(l.q@@ty)");
        Assert.Equal(new SourceLocation(1, 34, 3), service.GetDefinition(line, column));
    }

    [Fact]
    public void Renaming_a_field_changes_the_header_and_its_uses()
    {
        var (service, line, column) = At(Line + "let l = Line(\"tea\", 2)\nprint(l.q@@ty)");
        RenameResult result = service.Rename(line, column, "count");
        Assert.Null(result.Error);
        Assert.Equal(
            [(1, 34), (2, 25), (5, 9)],
            result.Locations.Select(l => (l.Line, l.Column)).Order().ToArray()
        );
    }

    [Fact]
    public void A_data_class_has_no_editor_problems()
    {
        Assert.Empty(
            Warnings(
                Line
                    + """
                    let l = Line("tea", 2)
                    let m = l.with({ qty: 3 })
                    match (m) { Line(p, q, _) => print(p, q) }
                    """
            )
        );
    }

    [Fact]
    public void A_data_class_argument_that_doesnt_fit_its_hint_is_a_warning()
    {
        Assert.Equal(
            ["Line(qty: number) is given a string."],
            Warnings(Line + "Line(\"tea\", \"two\")")
        );
    }

    // ---- Union hints ----

    [Fact]
    public void A_union_hint_takes_any_of_its_types()
    {
        Assert.Equal(
            ["1 a [1] nil"],
            Output(
                """
                fun show(x: number | string | list | nil): string { return str(x) }
                print(show(1), show("a"), show([1]), show(nil))
                """
            )
        );
    }

    [Fact]
    public void A_value_that_fits_no_part_of_a_union_is_an_error()
    {
        Assert.Contains(
            "show(x: number | string) was given a boolean.",
            Error("fun show(x: number | string) { return x }\nshow(true)")
        );
    }

    [Fact]
    public void A_union_can_name_classes()
    {
        Assert.Equal(
            ["ok", "ok"],
            Output(
                """
                class Circle {}
                data class Square(side)
                fun area(s: Circle | Square) { return "ok" }
                print(area(Circle()))
                print(area(Square(2)))
                """
            )
        );
        Assert.Contains(
            "area(s: Circle | Square) was given a number.",
            Error("class Circle {}\nclass Square {}\nfun area(s: Circle | Square) {}\narea(1)")
        );
    }

    [Fact]
    public void Signatures_show_a_union_as_written()
    {
        var (service, line, column) = At(
            "fun f(x: number | nil): string | nil { return nil }\nf(@@"
        );
        Assert.Equal(
            "f(x: number | nil): string | nil",
            service.GetSignatureHelp(line, column)!.Signatures[0].Label
        );
    }

    [Fact]
    public void The_editor_warns_when_a_value_fits_no_part_of_a_union()
    {
        Assert.Equal(
            ["f(x: number | string) is given a boolean."],
            Warnings("fun f(x: number | string) {}\nf(1)\nf(\"a\")\nf(true)")
        );
        Assert.Equal(
            ["'n' is hinted number | nil, but is given a string."],
            Warnings("let n: number | nil = \"x\"")
        );
    }

    [Fact]
    public void A_union_with_one_type_besides_nil_types_as_that_type()
    {
        var (service, line, column) = At("fun f(s: string | nil) {\n    s.@@\n}");
        Assert.Contains("upper", service.GetCompletions(line, column).Items.Select(i => i.Label));
    }

    [Fact]
    public void A_union_naming_nothing_known_is_reported_by_its_part()
    {
        LanguageService service = LanguageService.Create("fun f(x: number | Nope) {}");
        Assert.Contains(service.GetNameDiagnostics(), d =>
            d.Message.Contains("Nope") && d.Column == 19
        );
    }
}
