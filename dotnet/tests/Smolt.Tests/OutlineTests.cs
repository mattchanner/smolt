using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>The outline: the script's declarations, for the editor's side panel.</summary>
public class OutlineTests
{
    private const string Script = """
        let total = 0;
        let names = ["a", "b"];
        let twice = (x) => x * 2;

        // A shape.
        class Shape {
          init(name) { self.name = name; }
          describe() { return self.name; }
        }

        class Circle < Shape {
          init(r) { base.init("circle"); self.radius = r; }
          area() { return 3.14 * self.radius ** 2; }
        }

        fun outer(a, b) {
          fun inner() { return a; }
          let local = 1;
          return inner() + b;
        }

        print(outer(1, 2));
        """;

    private static IReadOnlyList<OutlineItem> Outline(string source) =>
        LanguageService.Create(source).GetOutline();

    private static string Describe(OutlineItem item) =>
        $"{item.Kind} {item.Name}{(item.Detail.Length > 0 ? " " + item.Detail : "")}";

    [Fact]
    public void Lists_top_level_declarations_in_order()
    {
        Assert.Equal(
            [
                "Variable total number",
                "Variable names list",
                "Function twice (x)",
                "Class Shape",
                "Class Circle < Shape",
                "Function outer (a, b)",
            ],
            Outline(Script).Select(Describe)
        );
    }

    [Fact]
    public void Classes_list_fields_then_methods()
    {
        OutlineItem circle = Outline(Script).Single(i => i.Name == "Circle");

        Assert.Equal(
            ["Field radius", "Method init (r)", "Method area ()"],
            circle.Children.Select(Describe)
        );
    }

    [Fact]
    public void Functions_list_their_nested_functions_but_not_locals()
    {
        OutlineItem outer = Outline(Script).Single(i => i.Name == "outer");

        Assert.Equal(["Function inner ()"], outer.Children.Select(Describe));
    }

    [Fact]
    public void Items_point_at_their_names_and_cover_their_bodies()
    {
        OutlineItem shape = Outline(Script).Single(i => i.Name == "Shape");

        Assert.Equal((6, 7), (shape.Line, shape.Column));
        Assert.Equal(6, shape.StartLine);
        Assert.Equal(9, shape.EndLine);
    }

    [Fact]
    public void The_item_at_a_line_is_the_innermost_one()
    {
        IReadOnlyList<OutlineItem> outline = Outline(Script);

        Assert.Equal("describe", OutlineItem.At(outline, 8)?.Name);
        Assert.Equal("Shape", OutlineItem.At(outline, 9)?.Name);
        Assert.Equal("inner", OutlineItem.At(outline, 17)?.Name);
        Assert.Equal("outer", OutlineItem.At(outline, 18)?.Name);
        Assert.Equal("names", OutlineItem.At(outline, 2)?.Name);
        Assert.Null(OutlineItem.At(outline, 22));
    }

    [Fact]
    public void A_script_being_typed_still_has_an_outline()
    {
        IReadOnlyList<OutlineItem> outline = Outline(
            "class A {\n  go() {\n    let x = \n  }\n}\nfun b("
        );

        Assert.Equal(["Class A", "Function b ()"], outline.Select(Describe));
        Assert.Equal(["Method go ()"], outline[0].Children.Select(Describe));
    }

    [Fact]
    public void An_empty_script_has_an_empty_outline()
    {
        Assert.Empty(Outline(""));
    }
}
