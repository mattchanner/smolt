using Smolt.Tooling;

namespace Smolt.Tests;

public class LanguageServiceTests
{
    /// <summary>Removes the '|' caret marker and returns the source with the caret's 1-based line and column.</summary>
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

    private static string[] Labels(string marked)
    {
        var (service, line, column) = At(marked);
        return service.GetCompletions(line, column).Items.Select(i => i.Label).ToArray();
    }

    private static HoverInfo? Hover(string marked)
    {
        var (service, line, column) = At(marked);
        return service.GetHover(line, column);
    }

    // ---- Completion ----

    [Fact]
    public void Completes_keywords_and_builtins_at_top_level()
    {
        string[] labels = Labels("|");

        Assert.Contains("let", labels);
        Assert.Contains("while", labels);
        Assert.Contains("clock", labels);
        Assert.Contains("Math", labels);
        Assert.DoesNotContain("self", labels);
        Assert.DoesNotContain("base", labels);
    }

    [Fact]
    public void Completes_globals_including_ones_declared_later()
    {
        string[] labels = Labels(
            """
            let first = 1;
            |
            fun later() {}
            class Shape {}
            """
        );

        Assert.Contains("first", labels);
        Assert.Contains("later", labels);
        Assert.Contains("Shape", labels);
    }

    [Fact]
    public void Completes_parameters_and_locals_declared_before_the_caret()
    {
        string[] labels = Labels(
            """
            fun f(alpha) {
                let beta = 1;
                |
                let gamma = 2;
            }
            """
        );

        Assert.Contains("alpha", labels);
        Assert.Contains("beta", labels);
        Assert.DoesNotContain("gamma", labels);
    }

    [Fact]
    public void Locals_are_not_offered_outside_their_scope()
    {
        string[] labels = Labels(
            """
            fun f(alpha) { let beta = 1; }
            |
            """
        );

        Assert.DoesNotContain("alpha", labels);
        Assert.DoesNotContain("beta", labels);
        Assert.Contains("f", labels);
    }

    [Fact]
    public void For_loop_variable_is_offered_inside_the_loop()
    {
        string[] labels = Labels(
            """
            for (let index = 0; index < 3; index++) {
                |
            }
            """
        );

        Assert.Contains("index", labels);
    }

    [Fact]
    public void Inner_declarations_shadow_outer_ones()
    {
        var (service, line, column) = At(
            """
            let value = 1;
            fun f(value) {
                |
            }
            """
        );

        CompletionItem item = Assert.Single(service.GetCompletions(line, column).Items, i =>
            i.Label == "value"
        );
        Assert.Equal(CompletionKind.Parameter, item.Kind);
    }

    [Fact]
    public void Self_and_base_are_offered_only_where_valid()
    {
        string[] inClass = Labels("class A { m() { | } }");
        string[] inSubclass = Labels("class A {} class B < A { m() { | } }");

        Assert.Contains("self", inClass);
        Assert.DoesNotContain("base", inClass);
        Assert.Contains("base", inSubclass);
    }

    [Fact]
    public void Lambda_parameters_are_offered_in_the_lambda_body()
    {
        string[] labels = Labels("let f = lambda (item) { return | };");

        Assert.Contains("item", labels);
    }

    [Fact]
    public void Partially_typed_word_sets_the_replace_start()
    {
        var (service, line, column) = At("let counter = 1;\nprint(cou|)");

        CompletionResult result = service.GetCompletions(line, column);

        Assert.Equal(7, result.ReplaceStartColumn);
        Assert.Contains(result.Items, i => i.Label == "counter");
    }

    [Fact]
    public void Item_kinds_and_details_describe_the_symbol()
    {
        var (service, line, column) = At(
            """
            fun area(width, height) {}
            class Box {}
            |
            """
        );

        CompletionItem function = service
            .GetCompletions(line, column)
            .Items.Single(i => i.Label == "area");
        CompletionItem @class = service
            .GetCompletions(line, column)
            .Items.Single(i => i.Label == "Box");

        Assert.Equal(CompletionKind.Function, function.Kind);
        Assert.Equal("fun area(width, height)", function.Detail);
        Assert.Equal(CompletionKind.Class, @class.Kind);
    }

    [Fact]
    public void Completes_math_members_after_a_dot()
    {
        var (service, line, column) = At("print(Math.|");

        CompletionResult result = service.GetCompletions(line, column);

        Assert.True(result.IsMemberCompletion);
        Assert.Contains(result.Items, i => i.Label == "sqrt" && i.Kind == CompletionKind.Method);
        Assert.Contains(result.Items, i => i.Label == "PI" && i.Kind == CompletionKind.Constant);
        Assert.DoesNotContain(result.Items, i => i.Label == "let");
    }

    [Fact]
    public void Completes_math_members_while_typing_the_member_name()
    {
        var (service, line, column) = At("print(Math.sq|)");

        CompletionResult result = service.GetCompletions(line, column);

        Assert.Equal(12, result.ReplaceStartColumn);
        Assert.Contains(result.Items, i => i.Label == "sqrt");
    }

    [Fact]
    public void Completes_list_methods_for_list_variables_and_literals()
    {
        string[] onVariable = Labels("let items = [1, 2];\nitems.|");
        string[] onLiteral = Labels("[1, 2].|");

        string[] expected = Smolt
            .Runtime.Library.List.Methods.Select(m => m.Name)
            .Concat(Smolt.Runtime.Library.List.Properties.Select(p => p.Name))
            .Order()
            .ToArray();
        Assert.Contains("map", expected);
        Assert.Equal(expected, onVariable.Order().ToArray());
        Assert.Equal(expected, onLiteral.Order().ToArray());
    }

    [Fact]
    public void Offers_nothing_after_a_dot_on_an_unknown_receiver()
    {
        string[] labels = Labels("fun f(x) { x.| }");

        Assert.Empty(labels);
    }

    [Fact]
    public void Offers_nothing_inside_strings_and_comments()
    {
        Assert.Empty(Labels("print(\"hel|lo\");"));
        Assert.Empty(Labels("// a com|ment"));
        Assert.Empty(Labels("print(1); // le|"));
    }

    [Fact]
    public void Completes_inside_a_function_while_the_current_statement_is_incomplete()
    {
        string[] labels = Labels(
            """
            fun f(alpha) {
                let beta = 1;
                be|
            }
            """
        );

        Assert.Contains("beta", labels);
        Assert.Contains("alpha", labels);
    }

    [Fact]
    public void Math_dot_inside_a_function_keeps_the_function_scope()
    {
        string[] labels = Labels(
            """
            fun f(alpha) {
                print(Math.|)
            }
            """
        );

        Assert.Contains("sqrt", labels);
    }

    // ---- Hover ----

    [Fact]
    public void Hover_on_a_function_call_shows_its_signature_and_declaration()
    {
        HoverInfo? hover = Hover(
            """
            fun fib(n) { return n; }
            print(fi|b(3));
            """
        );

        Assert.NotNull(hover);
        Assert.Equal("fun fib(n)", hover.Title);
        Assert.Contains("line 1", hover.Documentation);
    }

    [Fact]
    public void Hover_on_a_parameter_use()
    {
        HoverInfo? hover = Hover("fun f(count) { return co|unt; }");

        Assert.Equal("parameter count", hover?.Title);
    }

    [Fact]
    public void Hover_on_a_local_and_a_global_variable()
    {
        HoverInfo? local = Hover("fun f() { let total = 1; return to|tal; }");
        HoverInfo? global = Hover("let shapes = [];\nprint(sha|pes);");

        Assert.Equal("let total: number", local?.Title);
        Assert.Equal("let shapes: list", global?.Title);
        Assert.Contains("global", global?.Documentation);
    }

    [Fact]
    public void Hover_on_a_class_shows_its_superclass()
    {
        HoverInfo? hover = Hover("class A {}\nclass B < A {}\nprint(|B);");

        Assert.Equal("class B < A", hover?.Title);
    }

    [Fact]
    public void Hover_on_a_declaration_name_describes_it()
    {
        HoverInfo? hover = Hover("fun gre|et(name) {}");

        Assert.Equal("fun greet(name)", hover?.Title);
    }

    [Fact]
    public void Hover_on_a_method_declaration()
    {
        HoverInfo? hover = Hover("class Box { are|a(scale) {} }");

        Assert.Equal("method Box.area(scale)", hover?.Title);
    }

    [Fact]
    public void Hover_on_builtins_and_math_members()
    {
        Assert.Equal("clock()", Hover("print(cl|ock());")?.Title);
        Assert.Equal("Math", Hover("print(Ma|th.PI);")?.Title);
        Assert.Equal("sqrt(x)", Hover("print(Math.sq|rt(4));")?.Title);
        Assert.Equal("Returns the square root.", Hover("print(Math.sq|rt(4));")?.Documentation);
        Assert.StartsWith("PI = 3.14159", Hover("print(Math.P|I);")?.Title);
    }

    [Fact]
    public void Hover_on_a_list_method()
    {
        HoverInfo? hover = Hover("let items = [];\nitems.ad|d(1);");

        Assert.Equal("add(item)", hover?.Title);
    }

    [Fact]
    public void Hover_on_keywords_and_literals()
    {
        Assert.Equal("let", Hover("le|t x = 1;")?.Title);
        Assert.NotNull(Hover("le|t x = 1;")?.Documentation);
        Assert.Equal("number 42", Hover("print(4|2);")?.Title);
        Assert.Equal("string, 5 characters", Hover("print(\"he|llo\");")?.Title);
    }

    [Fact]
    public void Hover_on_an_undeclared_name()
    {
        HoverInfo? hover = Hover("print(miss|ing);");

        Assert.Equal("missing", hover?.Title);
        Assert.Contains("not declared", hover?.Documentation);
    }

    [Fact]
    public void Hover_on_whitespace_or_punctuation_returns_nothing()
    {
        Assert.Null(Hover("print(1);  |  "));
        Assert.Null(Hover("print(1|);"));
    }

    // ---- Definition ----

    [Fact]
    public void Definition_of_a_local_use_is_its_declaration()
    {
        var (service, line, column) = At(
            """
            fun f() {
                let total = 1;
                return to|tal;
            }
            """
        );

        SourceLocation? definition = service.GetDefinition(line, column);

        Assert.Equal(new SourceLocation(2, 9, 5), definition);
    }

    [Fact]
    public void Definition_of_a_global_function_declared_later()
    {
        var (service, line, column) = At(
            """
            fun a() { return |b(); }
            fun b() {}
            """
        );

        Assert.Equal(new SourceLocation(2, 5, 1), service.GetDefinition(line, column));
    }

    [Fact]
    public void Definition_of_a_builtin_is_unknown()
    {
        var (service, line, column) = At("print(cl|ock());");

        Assert.Null(service.GetDefinition(line, column));
    }
}
