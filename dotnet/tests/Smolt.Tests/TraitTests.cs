using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Traits: "trait Comparable { compare(other); lessThan(other) { ... } }" and "class Money with Comparable".</summary>
public class TraitTests
{
    private const string Comparable = """
        // Things that can be put in order.
        trait Comparable {
            // Below zero when self comes first.
            compare(other)
            lessThan(other) { return self.compare(other) < 0 }
            between(lo, hi) { return !self.lessThan(lo) and self.compare(hi) <= 0 }
        }

        data class Money(pence: number) with Comparable {
            compare(other) { return self.pence - other.pence }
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
        int index = marked.IndexOf("@@", StringComparison.Ordinal);
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        return (LanguageService.Create(marked.Remove(index, 2)), line, column);
    }

    private static Diagnostic[] Problems(string source)
    {
        LanguageService service = LanguageService.Create(source);
        Assert.Equal([], service.Analysis.Diagnostics.Select(d => d.Message));
        return [.. service.GetNameDiagnostics()];
    }

    private static string[] Messages(string source) => [.. Problems(source).Select(d => d.Message)];

    // ---- Running ----

    [Fact]
    public void A_class_gets_the_traits_default_methods()
    {
        Assert.Equal(
            ["true", "true", "false"],
            Output(
                Comparable
                    + """
                    print(Money(5).lessThan(Money(7)))
                    print(Money(5).between(Money(1), Money(5)))
                    print(Money(9).between(Money(1), Money(5)))
                    """
            )
        );
    }

    [Fact]
    public void A_class_method_wins_over_a_default_and_a_subclass_inherits_both()
    {
        Assert.Equal(
            ["Hi Ada", "Hello, Bo"],
            Output(
                """
                trait Named {
                    name(): string
                    greet() { return "Hello, " + self.name() }
                }
                class Person with Named {
                    init(n) { self.n = n }
                    name() { return self.n }
                    greet() { return "Hi " + self.n }
                }
                class Plain with Named {
                    init(n) { self.n = n }
                    name() { return self.n }
                }
                class Child < Plain {}
                print(Person("Ada").greet())
                print(Child("Bo").greet())
                """
            )
        );
    }

    [Fact]
    public void A_required_method_may_come_from_the_superclass()
    {
        Assert.Equal(
            ["Ada"],
            Output(
                """
                trait Named { name() }
                class Base { name() { return "Ada" } }
                class Child < Base with Named {}
                print(Child().name())
                """
            )
        );
    }

    [Fact]
    public void A_default_getter_is_given_too()
    {
        Assert.Equal(
            ["[5]"],
            Output(
                """
                trait Boxed { value(); boxed { return [self.value()] } }
                class Five with Boxed { value() { return 5 } }
                print(Five().boxed)
                """
            )
        );
    }

    [Fact]
    public void Is_hints_and_patterns_accept_a_class_that_takes_the_trait()
    {
        Assert.Equal(
            ["true false true", "Money(pence: 1)", "comparable"],
            Output(
                Comparable
                    + """
                    trait Other { }
                    class Cash with Comparable { compare(o) { return 0 } }
                    class Sub < Cash {}
                    print(Money(1) is Comparable, Money(1) is Other, Sub() is Comparable)
                    fun least(a: Comparable, b: Comparable) { return a.lessThan(b) ? a : b }
                    print(least(Money(4), Money(1)))
                    match (Money(3)) {
                        Comparable c => print("comparable")
                        _ => print("not")
                    }
                    """
            )
        );
    }

    [Fact]
    public void A_value_that_doesnt_take_the_trait_doesnt_fit_its_hint()
    {
        Assert.Contains(
            "least(a: Comparable) was given a number.",
            Error(Comparable + "fun least(a: Comparable) { return a }\nleast(1)")
        );
    }

    [Theory]
    [InlineData(
        "class Bad with Comparable { }",
        "Bad doesn't have compare(other), which Comparable needs."
    )]
    [InlineData(
        "trait A { f() { return 1 } }\ntrait B { f() { return 2 } }\nclass D with A, B { }",
        "A and B both give D a 'f', so it must have its own."
    )]
    [InlineData(
        "class C with Money { }",
        "A class takes traits after 'with', and Money is the class Money."
    )]
    [InlineData(
        "class C with Comparable, Comparable { compare(o) { return 0 } }",
        "C takes Comparable twice."
    )]
    [InlineData("Comparable()", "Comparable is a trait, so it can't be made")]
    [InlineData(
        "Comparable.lessThan",
        "Comparable is a trait: its methods are called on an instance"
    )]
    public void Trait_mistakes_are_runtime_errors(string source, string message)
    {
        Assert.Contains(message, Error(Comparable + source));
    }

    [Fact]
    public void Two_traits_giving_one_name_is_fine_when_the_class_has_its_own()
    {
        Assert.Equal(
            ["3"],
            Output(
                """
                trait A { f() { return 1 } }
                trait B { f() { return 2 } }
                class D with A, B { f() { return 3 } }
                print(D().f())
                """
            )
        );
    }

    [Theory]
    [InlineData("trait T { x = 1 }", "A trait can't have fields")]
    [InlineData("trait T { static f() { } }", "A trait can't have static methods")]
    [InlineData("trait T { set x(v) { } }", "A trait can't have setters.")]
    [InlineData("trait T { init() }", "A trait can't require init")]
    [InlineData("trait T { f()\n f() }", "The trait already has a 'f'.")]
    [InlineData("class A with A { }", "A class can't take itself as a trait.")]
    public void Trait_declaration_mistakes_are_reported_before_running(
        string source,
        string message
    )
    {
        Assert.Contains(message, Error(source));
    }

    [Fact]
    public void Trait_and_with_are_still_ordinary_names()
    {
        Assert.Equal(["3"], Output("let trait = 1\nlet with = 2\nprint(trait + with)"));
    }

    [Fact]
    public void A_trait_from_another_module_can_be_taken()
    {
        string folder = Directory.CreateTempSubdirectory("smolt-traits").FullName;
        try
        {
            File.WriteAllText(
                Path.Combine(folder, "order.smolt"),
                "trait Ordered { rank()\n before(o) { return self.rank() < o.rank() } }"
            );
            SmoltRunner runner = new();
            runner.Smolt.BaseDirectory = folder;
            RunResult result = runner.Run(
                """
                import "order.smolt" as order;
                class Job with order.Ordered { init(r) { self.r = r } rank() { return self.r } }
                print(Job(1).before(Job(2)), Job(1) is order.Ordered)
                """
            );
            Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
            Assert.Equal(["true true"], result.Output);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Help_describes_a_trait_and_the_classes_taking_it()
    {
        string[] output = Output(Comparable + "help(Comparable)\nhelp(Money)");
        string text = string.Join("\n", output);
        Assert.Contains("trait Comparable", text);
        Assert.Contains("Things that can be put in order.", text);
        Assert.Contains("Required methods", text);
        Assert.Contains("compare(other)", text);
        Assert.Contains("data class Money with Comparable", text);
        Assert.Contains("lessThan(other)", text);
    }

    // ---- The editor ----

    [Fact]
    public void An_instance_completes_the_traits_methods()
    {
        var (service, line, column) = At(Comparable + "Money(1).@@");
        string[] labels = service.GetCompletions(line, column).Items.Select(i => i.Label).ToArray();
        Assert.Equal(["between", "compare", "lessThan", "pence", "with"], labels);
    }

    [Fact]
    public void A_value_hinted_with_a_trait_completes_its_methods()
    {
        var (service, line, column) = At(Comparable + "fun f(x: Comparable) { x.@@ }");
        string[] labels = service.GetCompletions(line, column).Items.Select(i => i.Label).ToArray();
        Assert.Equal(["between", "compare", "lessThan"], labels);
    }

    [Fact]
    public void Go_to_definition_on_a_default_method_finds_it_in_the_trait()
    {
        var (service, line, column) = At(Comparable + "Money(1).less@@Than(Money(2))");
        Assert.Equal(new SourceLocation(5, 5, 8), service.GetDefinition(line, column));
    }

    [Fact]
    public void Hover_on_a_trait_and_its_keywords()
    {
        var (service, line, column) = At(Comparable + "let c = Compa@@rable");
        Assert.Equal("trait Comparable", service.GetHover(line, column)!.Title);
        (service, line, column) = At("tr@@ait T { f() }");
        Assert.Equal("trait", service.GetHover(line, column)!.Title);
        (service, line, column) = At("trait T { f() }\nclass A wi@@th T { f() { } }");
        Assert.Equal("with", service.GetHover(line, column)!.Title);
        (service, line, column) = At(Comparable + "Money(1).com@@pare");
        Assert.Contains("method Money.compare(other)", service.GetHover(line, column)!.Title);
    }

    [Fact]
    public void A_correct_script_has_no_editor_problems()
    {
        Assert.Empty(
            Problems(
                Comparable
                    + """
                    fun least(a: Comparable, b: Comparable) { return a.lessThan(b) ? a : b }
                    print(least(Money(1), Money(2)))
                    print(Money(1) is Comparable)
                    """
            )
        );
    }

    [Fact]
    public void The_editor_reports_a_missing_required_method_and_adds_it()
    {
        string source = Comparable + "class Bad with Comparable {\n    f() { }\n}\n";
        LanguageService service = LanguageService.Create(source);
        Diagnostic problem = Assert.Single(service.GetNameDiagnostics());
        Assert.Equal("Bad doesn't have compare(other), which Comparable needs.", problem.Message);

        CodeFix fix = Assert.Single(service.GetFixes(problem));
        Assert.Equal("Add compare to Bad", fix.Title);
        string fixedSource = Apply(source, fix);
        Assert.Contains(
            "class Bad with Comparable {\n    f() { }\n    compare(other) {\n    }\n}",
            fixedSource
        );
        Assert.Empty(LanguageService.Create(fixedSource).GetNameDiagnostics());
    }

    [Fact]
    public void A_required_method_from_the_superclass_is_not_reported()
    {
        Assert.Empty(
            Messages(
                """
                trait Named { name() }
                class Base { name() { return "Ada" } }
                class Child < Base with Named {}
                """
            )
        );
    }

    [Fact]
    public void The_editor_warns_when_a_value_doesnt_take_the_hinted_trait()
    {
        Diagnostic problem = Assert.Single(
            Problems(Comparable + "class Plain {}\nfun f(x: Comparable) { }\nf(Plain())")
        );
        Assert.True(problem.IsWarning);
    }

    [Fact]
    public void Undeclared_trait_keywords_are_not_reported()
    {
        Assert.Empty(Problems("trait T { f() }\nclass A with T { f() { } }"));
    }

    private static string Apply(string source, CodeFix fix)
    {
        string[] lines = source.Split('\n');
        foreach (TextEdit edit in fix.Edits.Reverse())
        {
            string line = lines[edit.Line - 1];
            lines[edit.Line - 1] =
                line[..(edit.Column - 1)] + edit.NewText + line[(edit.Column - 1 + edit.Length)..];
        }

        return string.Join("\n", lines);
    }
}
