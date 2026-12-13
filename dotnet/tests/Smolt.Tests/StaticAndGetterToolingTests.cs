using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Completion, hover, type inference and the outline for static methods and getters.</summary>
public class StaticAndGetterToolingTests
{
    private const string Shapes = """
        class Shape {
          init(name) { self.name = name; }
          static unit() { return Shape("unit"); }
          static count { return 2; }
          label { return "shape: " + self.name; }
          describe() { return self.label; }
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

    private static CompletionItem[] Members(string marked)
    {
        var (service, line, column) = At(marked);
        CompletionResult result = service.GetCompletions(line, column);
        Assert.True(result.IsMemberCompletion);
        return result.Items.ToArray();
    }

    private static string[] Labels(string marked) => Members(marked).Select(i => i.Label).ToArray();

    [Fact]
    public void The_class_offers_its_static_members_only()
    {
        Assert.Equal(["count", "unit"], Labels(Shapes + "Shape.|"));
    }

    [Fact]
    public void An_instance_offers_fields_getters_and_instance_methods_only()
    {
        Assert.Equal(["describe", "label", "name"], Labels(Shapes + "let s = Shape(\"a\");\ns.|"));
    }

    [Fact]
    public void Getters_are_offered_as_properties()
    {
        CompletionItem label = Members(Shapes + "let s = Shape(\"a\");\ns.|")
            .Single(i => i.Label == "label");

        Assert.Equal(CompletionKind.Field, label.Kind);
        Assert.Equal("getter Shape.label", label.Detail);
    }

    [Fact]
    public void A_static_method_result_and_a_getter_value_are_inferred()
    {
        Assert.Contains("describe", Labels(Shapes + "Shape.unit().|"));
        Assert.Contains("upper", Labels(Shapes + "Shape(\"a\").label.|"));
    }

    [Fact]
    public void Self_in_a_static_method_is_the_class()
    {
        Assert.Equal(
            ["count", "unit"],
            Labels(
                """
                class Shape {
                  static unit() { return self.|; }
                  static count { return 2; }
                  describe() { return 1; }
                }
                """
            )
        );
    }

    [Fact]
    public void Base_in_a_static_method_offers_the_superclass_statics()
    {
        Assert.Equal(
            ["make"],
            Labels(
                """
                class Shape { static make() { return 1; } area() { return 0; } }
                class Circle < Shape {
                  static make() { return base.|; }
                }
                """
            )
        );
    }

    [Fact]
    public void Hover_on_a_static_call_and_a_getter()
    {
        var (service, line, column) = At(Shapes + "print(Shape.un|it());");
        Assert.Contains("static method Shape.unit()", service.GetHover(line, column)?.Title);

        (service, line, column) = At(Shapes + "print(Shape(\"a\").lab|el);");
        Assert.Contains("getter Shape.label", service.GetHover(line, column)?.Title);
    }

    [Fact]
    public void Outline_marks_static_methods_and_getters()
    {
        OutlineItem shape = LanguageService.Create(Shapes).GetOutline().Single();

        Assert.Equal(
            [
                "name",
                "init (name)",
                "unit static ()",
                "count static getter",
                "label getter",
                "describe ()",
            ],
            shape.Children.Select(c => c.Detail.Length > 0 ? $"{c.Name} {c.Detail}" : c.Name)
        );
    }

    [Fact]
    public void Static_fields_set_through_self_are_not_instance_fields()
    {
        string[] labels = Labels(
            """
            class Counter {
              static reset() { self.total = 0; }
            }
            Counter().|
            """
        );

        Assert.DoesNotContain("total", labels);
    }
}
