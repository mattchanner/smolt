using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Completion, hover, navigation, the outline and editor problems for setters.</summary>
public class SetterToolingTests
{
    private const string Circle = """
        class Circle {
          init(radius) { self.radius = radius; }
          area { return 3 * self.radius ** 2; }
          set area(value) { self.radius = (value / 3) ** 0.5; }
          diameter { return self.radius * 2; }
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

    private static int LineOf(string source, string text) =>
        source.Replace("\r\n", "\n").Split('\n').ToList().FindIndex(l => l.Contains(text)) + 1;

    private static string[] Words(string marked)
    {
        var (service, line, column) = At(marked);
        CompletionResult result = service.GetCompletions(line, column);
        Assert.False(result.IsMemberCompletion);
        return result.Items.Select(i => i.Label).ToArray();
    }

    [Theory]
    [InlineData("class Circle {\n  |\n}")]
    [InlineData("class Circle {\n  s|\n}")]
    [InlineData("class Circle {\n  area { return 1; }\n  se|\n}")]
    [InlineData("class Circle { |}")]
    [InlineData("class Circle { area { return 1; } |}")]
    public void Set_is_offered_where_a_class_member_can_start(string marked)
    {
        var (service, line, column) = At(marked);
        CompletionItem set = service
            .GetCompletions(line, column)
            .Items.Single(i => i.Label == "set");

        Assert.Equal(CompletionKind.Keyword, set.Kind);
        Assert.Equal(KeywordDocs.For("set"), set.Documentation);
    }

    [Theory]
    [InlineData("|")]
    [InlineData("s|")]
    [InlineData("fun f() {\n  s|\n}")]
    [InlineData("class Circle {\n  area { s| }\n}")]
    [InlineData("class Circle {\n  area() {\n    s|\n  }\n}")]
    [InlineData("class Circle {\n  init(radius, s|) { }\n}")]
    public void Set_is_not_offered_outside_a_class_body(string marked)
    {
        Assert.DoesNotContain("set", Words(marked));
    }

    [Fact]
    public void Completion_lists_a_property_with_a_getter_and_a_setter_once()
    {
        CompletionItem[] items = Members(Circle + "let c = Circle(1);\nc.|");

        Assert.Equal(["area", "diameter", "radius"], items.Select(i => i.Label));
        CompletionItem area = items.Single(i => i.Label == "area");
        Assert.Equal(CompletionKind.Field, area.Kind);
        Assert.Equal("getter Circle.area", area.Detail);
    }

    [Fact]
    public void A_setter_alone_is_offered_as_a_property()
    {
        CompletionItem log = Members(
                """
                class Log { set line(text) { } }
                Log().|
                """
            )
            .Single();

        Assert.Equal(("line", CompletionKind.Field), (log.Label, log.Kind));
    }

    [Fact]
    public void Hover_shows_the_getter_type_and_whether_it_can_be_set()
    {
        var (service, line, column) = At(Circle + "let c = Circle(1);\nprint(c.ar|ea);");
        HoverInfo? area = service.GetHover(line, column);
        (service, line, column) = At(Circle + "let c = Circle(1);\nprint(c.diam|eter);");
        HoverInfo? diameter = service.GetHover(line, column);

        Assert.Equal("getter Circle.area: number", area?.Title);
        Assert.Contains("Has a setter, so it can be assigned.", area?.Documentation);
        Assert.Contains("Read-only: it has no setter.", diameter?.Documentation);
    }

    [Fact]
    public void Hover_on_set_explains_the_keyword()
    {
        var (service, line, column) = At(Circle.Replace("set area", "s|et area"));

        HoverInfo? hover = service.GetHover(line, column);

        Assert.Equal("set", hover?.Title);
        Assert.Contains("Declares a setter", hover?.Documentation);
    }

    [Fact]
    public void Outline_lists_the_setter_beside_its_getter()
    {
        OutlineItem circle = LanguageService
            .Create(
                """
                class Circle {
                  set area(value) { }
                  init(radius) { self.radius = radius; }
                  area { return 1; }
                  static set count(n) { }
                }
                """
            )
            .GetOutline()
            .Single();

        Assert.Equal(
            [
                "radius",
                "init (radius)",
                "area getter",
                "area setter (value)",
                "count static setter (n)",
            ],
            circle.Children.Select(c => c.Detail.Length > 0 ? $"{c.Name} {c.Detail}" : c.Name)
        );
    }

    [Fact]
    public void Go_to_definition_on_an_assignment_finds_the_setter_and_on_a_read_the_getter()
    {
        string source = Circle + "let c = Circle(1);\nc.area = 12;\nprint(c.area);\n";
        LanguageService service = LanguageService.Create(source);
        int write = LineOf(source, "c.area = 12"),
            read = LineOf(source, "print(c.area)");

        Assert.Equal(LineOf(source, "set area"), service.GetDefinition(write, 3)?.Line);
        Assert.Equal(LineOf(source, "area { return"), service.GetDefinition(read, 9)?.Line);
    }

    [Fact]
    public void References_and_rename_cover_the_getter_and_setter_together()
    {
        string source = Circle + "let c = Circle(1);\nc.area = 12;\nc.area += 1;\nprint(c.area);\n";
        LanguageService service = LanguageService.Create(source);
        int getter = LineOf(source, "area { return");

        IReadOnlyList<SourceLocation> references = service.FindReferences(getter, 3);
        RenameResult rename = service.Rename(LineOf(source, "c.area = 12"), 3, "size");

        Assert.Equal(5, references.Count);
        Assert.Contains(references, r => r.Line == LineOf(source, "set area"));
        Assert.Null(rename.Error);
        Assert.Equal(
            references.Select(r => (r.Line, r.Column)),
            rename.Locations.Select(r => (r.Line, r.Column))
        );
    }

    [Fact]
    public void Assigning_a_getter_with_no_setter_is_an_editor_problem()
    {
        string source =
            Circle
            + """
                let c = Circle(1);
                c.area = 12;
                c.diameter = 4;
                c.diameter += 1;
                c.diameter++;
                """;

        Diagnostic[] problems = LanguageService.Create(source).GetNameDiagnostics().ToArray();

        Assert.Equal(
            [
                LineOf(source, "c.diameter = 4"),
                LineOf(source, "c.diameter += 1"),
                LineOf(source, "c.diameter++"),
            ],
            problems.Select(p => p.Line)
        );
        Assert.All(problems, p =>
            Assert.Equal("'diameter' has a getter but no setter.", p.Message)
        );
        Assert.All(problems, p => Assert.False(p.IsWarning));
    }

    [Fact]
    public void Assigning_through_self_and_base_is_checked_too()
    {
        string source = """
            class Box {
              init() { self.size = 3; }
              size { return 1; }
            }
            class Crate < Box {
              grow() { base.size = 2; }
            }
            """;

        Diagnostic[] problems = LanguageService.Create(source).GetNameDiagnostics().ToArray();

        Assert.Equal([2, 6], problems.Select(p => p.Line));
    }

    [Fact]
    public void A_setter_assigning_through_self_makes_no_field()
    {
        CompletionItem[] items = Members(
            """
            class Temperature {
              init() { self.celsius = 0; }
              celsius { return self._c; }
              set celsius(value) { self._c = value; }
            }
            Temperature().|
            """
        );

        // _c is private to the class, so it isn't offered outside it.
        Assert.Equal(["celsius"], items.Select(i => i.Label));
        Assert.Equal(CompletionKind.Field, items[0].Kind);
        Assert.Equal("getter Temperature.celsius", items[0].Detail);
    }

    [Fact]
    public void The_set_keyword_and_a_method_named_set_are_not_problems()
    {
        string source =
            Circle
            + """
                class Store {
                  set(key, value) { return self; }
                }
                Store().set("a", 1);
                print(Set([1]));
                """;

        Assert.Empty(LanguageService.Create(source).GetNameDiagnostics());
    }
}
