using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Phase 2: inferred members, signature help, doc comments, references and rename.</summary>
public class LanguageServiceMemberTests
{
    private static (LanguageService Service, int Line, int Column) At(string marked)
    {
        marked = marked.Replace("\r\n", "\n");
        int index = marked.IndexOf('|');
        Assert.True(index >= 0, "missing | marker");
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        return (LanguageService.Create(marked.Remove(index, 1)), line, column);
    }

    private static string[] Members(string marked)
    {
        var (service, line, column) = At(marked);
        CompletionResult result = service.GetCompletions(line, column);
        Assert.True(result.IsMemberCompletion);
        return result.Items.Select(i => i.Label).Order().ToArray();
    }

    private const string Shapes = """
        class Shape {
            init(name) { self.name = name; }
            describe() { return self.name; }
        }

        class Circle < Shape {
            init(radius) {
                base.init("circle");
                self.radius = radius;
            }

            area() { return 3.14 * self.radius * self.radius; }
            grow(by) { return Circle(self.radius + by); }
        }

        """;

    // ---- Member completion ----

    [Fact]
    public void Self_offers_methods_and_fields_including_inherited_ones()
    {
        string[] members = Members(
            Shapes.Replace("return 3.14 * self.radius * self.radius;", "self.|")
        );

        Assert.Equal(["area", "describe", "grow", "name", "radius"], members);
    }

    [Fact]
    public void Variable_initialised_with_a_constructor_call_offers_the_class_members()
    {
        string[] members = Members(Shapes + "let c = Circle(2);\nc.|");

        Assert.Equal(["area", "describe", "grow", "name", "radius"], members);
    }

    [Fact]
    public void Constructor_call_result_offers_the_class_members()
    {
        string[] members = Members(Shapes + "Circle(2).|");

        Assert.Contains("area", members);
    }

    [Fact]
    public void Method_returning_a_new_instance_offers_its_members()
    {
        string[] members = Members(Shapes + "let c = Circle(2);\nc.grow(1).|");

        Assert.Contains("area", members);
    }

    [Fact]
    public void Field_holding_an_instance_offers_its_members()
    {
        string[] members = Members(
            Shapes
                + """
                class Holder {
                    init() { self.shape = Circle(1); }
                    show() { self.shape.| }
                }
                """
        );

        Assert.Contains("area", members);
    }

    [Fact]
    public void Variable_copied_from_a_typed_variable_keeps_its_type()
    {
        string[] members = Members(Shapes + "let a = Circle(1);\nlet b = a;\nb.|");

        Assert.Contains("radius", members);
    }

    [Fact]
    public void Member_completion_works_while_typing_the_member()
    {
        var (service, line, column) = At(Shapes + "let c = Circle(2);\nc.ar|");

        CompletionResult result = service.GetCompletions(line, column);

        Assert.Contains(result.Items, i => i.Label == "area" && i.Kind == CompletionKind.Method);
        Assert.Contains(result.Items, i => i.Label == "radius" && i.Kind == CompletionKind.Field);
    }

    [Fact]
    public void Init_is_not_offered_as_a_member()
    {
        string[] members = Members(Shapes + "Circle(2).|");

        Assert.DoesNotContain("init", members);
    }

    [Fact]
    public void Parameters_have_no_known_type()
    {
        string[] members = Members(Shapes + "fun f(shape) { shape.| }");

        Assert.Empty(members);
    }

    // ---- Member hover and definition ----

    [Fact]
    public void Hover_on_a_method_call_through_an_inferred_instance()
    {
        var (service, line, column) = At(Shapes + "let c = Circle(2);\nprint(c.ar|ea());");

        Assert.Equal("method Circle.area()", service.GetHover(line, column)?.Title);
    }

    [Fact]
    public void Hover_on_an_inherited_method()
    {
        var (service, line, column) = At(Shapes + "let c = Circle(2);\nprint(c.descr|ibe());");

        Assert.Equal("method Shape.describe()", service.GetHover(line, column)?.Title);
    }

    [Fact]
    public void Hover_on_a_field()
    {
        var (service, line, column) = At(Shapes + "let c = Circle(2);\nprint(c.rad|ius);");

        Assert.Equal("field Circle.radius", service.GetHover(line, column)?.Title);
    }

    [Fact]
    public void Hover_on_self_names_the_class()
    {
        var (service, line, column) = At("class Box { m() { return se|lf; } }");

        Assert.Equal("self: Box instance", service.GetHover(line, column)?.Title);
    }

    [Fact]
    public void Hover_on_a_variable_shows_its_inferred_type()
    {
        var (service, line, column) = At(Shapes + "let c = Circle(2);\nprint(|c);");

        Assert.Equal("let c: Circle instance", service.GetHover(line, column)?.Title);
    }

    [Fact]
    public void Definition_of_a_method_through_an_instance()
    {
        var (service, line, column) = At(Shapes + "let c = Circle(2);\nprint(c.ar|ea());");

        Assert.Equal(new SourceLocation(12, 5, 4), service.GetDefinition(line, column));
    }

    [Fact]
    public void Definition_of_a_field_is_its_first_assignment()
    {
        var (service, line, column) = At(Shapes + "let c = Circle(2);\nprint(c.rad|ius);");

        Assert.Equal(new SourceLocation(9, 14, 6), service.GetDefinition(line, column));
    }

    // ---- Doc comments ----

    [Fact]
    public void Comments_directly_above_a_declaration_document_it()
    {
        var (service, line, column) = At(
            """
            // Returns the nth Fibonacci number.
            // Slow: exponential time.
            fun fib(n) { return n; }
            print(fi|b(3));
            """
        );

        HoverInfo? hover = service.GetHover(line, column);

        Assert.StartsWith(
            "Returns the nth Fibonacci number.\nSlow: exponential time.",
            hover?.Documentation
        );
    }

    [Fact]
    public void Comments_separated_by_a_blank_line_or_after_code_are_not_docs()
    {
        var (service, line, column) = At(
            """
            // File header.

            let a = 1; // trailing
            fun f() {}
            print(|f);
            """
        );

        Assert.DoesNotContain("trailing", service.GetHover(line, column)?.Documentation);
        Assert.DoesNotContain("header", service.GetHover(line, column)?.Documentation);
    }

    [Fact]
    public void Method_doc_comments_show_in_member_completion()
    {
        var (service, line, column) = At(
            """
            class Box {
                // The area in square units.
                area() { return 1; }
            }
            Box().|
            """
        );

        CompletionItem area = service
            .GetCompletions(line, column)
            .Items.Single(i => i.Label == "area");

        Assert.Equal("The area in square units.", area.Documentation);
    }

    // ---- Signature help ----

    [Fact]
    public void Signature_help_for_a_function_call()
    {
        var (service, line, column) = At("fun area(width, height) {}\narea(1, |");

        SignatureHelp? help = service.GetSignatureHelp(line, column);

        Assert.NotNull(help);
        SignatureInfo signature = Assert.Single(help.Signatures);
        Assert.Equal("area(width, height)", signature.Label);
        Assert.Equal(["width", "height"], signature.Parameters);
        Assert.Equal(1, help.ActiveParameter);
    }

    [Fact]
    public void Signature_help_for_a_class_uses_its_initializer()
    {
        var (service, line, column) = At(Shapes + "Circle(|");

        SignatureHelp? help = service.GetSignatureHelp(line, column);

        Assert.Equal("Circle(radius)", help?.Signatures.Single().Label);
        Assert.Equal(0, help?.ActiveParameter);
    }

    [Fact]
    public void Signature_help_for_a_method_through_an_instance()
    {
        var (service, line, column) = At(Shapes + "let c = Circle(1);\nc.grow(|");

        Assert.Equal("grow(by)", service.GetSignatureHelp(line, column)?.Signatures.Single().Label);
    }

    [Fact]
    public void Signature_help_lists_math_overloads()
    {
        var (service, line, column) = At("print(Math.round(2.5, |");

        SignatureHelp? help = service.GetSignatureHelp(line, column);

        Assert.NotNull(help);
        Assert.True(help.Signatures.Count >= 2);
        Assert.Equal(2, help.Signatures[help.ActiveSignature].Parameters.Count);
        Assert.Equal(1, help.ActiveParameter);
    }

    [Fact]
    public void Signature_help_ignores_commas_in_nested_calls_and_lists()
    {
        var (service, line, column) = At("fun f(a, b, c) {}\nf(g(1, 2), [3, 4], |");

        Assert.Equal(2, service.GetSignatureHelp(line, column)?.ActiveParameter);
    }

    [Fact]
    public void Signature_help_for_a_lambda_variable()
    {
        var (service, line, column) = At("let add = lambda (x, y) { return x + y; };\nadd(|");

        Assert.Equal(
            "add(x, y)",
            service.GetSignatureHelp(line, column)?.Signatures.Single().Label
        );
    }

    [Fact]
    public void No_signature_help_outside_a_call_or_after_it_closes()
    {
        Assert.Null(At("let a = 1|").Service.GetSignatureHelp(1, 10));
        var (service, line, column) = At("fun f(a) {}\nf(1)|");
        Assert.Null(service.GetSignatureHelp(line, column));
    }

    // ---- References ----

    [Fact]
    public void References_to_a_local_include_the_declaration()
    {
        var (service, line, column) = At(
            """
            fun f() {
                let total = 1;
                total = total + 1;
                return to|tal;
            }
            let total = 5;
            """
        );

        IReadOnlyList<SourceLocation> references = service.FindReferences(line, column);

        Assert.Equal([new(2, 9, 5), new(3, 5, 5), new(3, 13, 5), new(4, 12, 5)], references);
    }

    [Fact]
    public void References_to_a_global_function_across_scopes()
    {
        var (service, line, column) = At(
            """
            fun helper() {}
            fun a() { helper(); }
            |helper();
            """
        );

        Assert.Equal(3, service.FindReferences(line, column).Count);
    }

    [Fact]
    public void References_to_a_method_include_calls_through_inferred_instances_and_subclasses()
    {
        var (service, line, column) = At(
            Shapes
                + """
                let c = Circle(1);
                print(c.describe());
                print(Shape("x").describe());
                print(Shape("y").descr|ibe());
                """
        );

        IReadOnlyList<SourceLocation> references = service.FindReferences(line, column);

        Assert.Equal(4, references.Count); // the declaration and three calls
        Assert.Contains(new SourceLocation(3, 5, 8), references);
    }

    [Fact]
    public void References_to_a_field_include_every_access()
    {
        var (service, line, column) = At(Shapes + "let c = Circle(1);\nprint(c.radi|us);");

        // Assigned in init, read twice in area, once in grow, and once here.
        Assert.Equal(5, service.FindReferences(line, column).Count);
    }

    // ---- Rename ----

    [Fact]
    public void Rename_a_local_variable()
    {
        var (service, line, column) = At(
            "fun f() { let total = 1; return to|tal; }\nlet total = 2;"
        );

        RenameResult result = service.Rename(line, column, "sum");

        Assert.Null(result.Error);
        Assert.Equal([new(1, 15, 5), new(1, 33, 5)], result.Locations);
    }

    [Fact]
    public void Rename_a_method_updates_declaration_and_calls()
    {
        var (service, line, column) = At(Shapes + "let c = Circle(1);\nprint(c.ar|ea());");

        RenameResult result = service.Rename(line, column, "size");

        Assert.Null(result.Error);
        Assert.Equal(2, result.Locations.Count);
    }

    [Theory]
    [InlineData("while", "is a keyword")]
    [InlineData("2fast", "isn't a valid name")]
    [InlineData("has space", "isn't a valid name")]
    public void Rename_rejects_invalid_names(string newName, string expected)
    {
        var (service, line, column) = At("let a|b = 1;");

        Assert.Contains(expected, service.Rename(line, column, newName).Error);
    }

    [Fact]
    public void Rename_rejects_a_name_already_declared_in_the_same_scope()
    {
        var (service, line, column) = At("fun f() { let a = 1; let |b = 2; }");

        Assert.Contains("already declared", service.Rename(line, column, "a").Error);
    }

    [Fact]
    public void Rename_of_a_builtin_is_refused()
    {
        var (service, line, column) = At("print(cl|ock());");

        Assert.Contains("built-in", service.Rename(line, column, "time").Error);
    }

    // ---- Folding ----

    [Fact]
    public void Folding_ranges_cover_multi_line_braces_only()
    {
        LanguageService service = LanguageService.Create(
            """
            class Box {
              area() { return 1; }
              size() {
                return 2;
              }
            }
            let f = lambda (x) {
              return x;
            };
            """
        );

        Assert.Equal(
            [
                new FoldingRange(1, 11, 6, 1),
                new FoldingRange(3, 10, 5, 3),
                new FoldingRange(7, 20, 9, 1),
            ],
            service.GetFoldingRanges()
        );
    }

    [Fact]
    public void Folding_ignores_braces_left_unclosed()
    {
        LanguageService service = LanguageService.Create("fun f() {\n  print(1);\n");

        Assert.Empty(service.GetFoldingRanges());
    }
}
