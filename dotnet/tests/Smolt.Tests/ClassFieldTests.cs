using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Fields declared in a class body, "balance = 0", set on each instance before init runs.</summary>
public class ClassFieldTests
{
    private const string Account = """
        class Account {
            owner: string
            balance = 0
            history = []

            init(owner) {
                self.owner = owner
            }

            deposit(n) {
                self.balance += n
                self.history.add(n)
            }
        }

        """;

    private static RunResult Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result;
    }

    [Fact]
    public void Each_instance_gets_its_own_fields_before_init_runs()
    {
        RunResult result = Run(
            Account
                + """
                let a = Account("Ada")
                let b = Account("Bo")
                a.deposit(5)
                print(a.owner, a.balance, a.history, b.balance, b.history)
                """
        );

        Assert.Equal(["Ada 5 [5] 0 []"], result.Output);
    }

    [Fact]
    public void Values_are_worked_out_for_each_instance_in_order()
    {
        RunResult result = Run(
            """
            let made = 0
            class Ticket {
                number = made += 1
                label = "#${self.number}"
            }
            print(Ticket().label, Ticket().label)
            """
        );

        Assert.Equal(["#1 #2"], result.Output);
    }

    [Fact]
    public void A_class_without_init_gets_its_fields()
    {
        RunResult result = Run("class Point { x = 1; y = 2 }\nlet p = Point()\nprint(p.x + p.y)");

        Assert.Equal(["3"], result.Output);
    }

    [Fact]
    public void A_superclass_sets_its_fields_first_and_init_can_change_them()
    {
        RunResult result = Run(
            """
            class Base {
                kind = "base"
                size = 1
            }
            class Box < Base {
                kind = "box"
                init(size) { self.size = size }
            }
            let b = Box(3)
            print(b.kind, b.size)
            """
        );

        Assert.Equal(["box 3"], result.Output);
    }

    [Fact]
    public void A_field_value_may_use_self_and_methods()
    {
        RunResult result = Run(
            """
            class Square {
                side = 3
                area = self.measure()
                measure() { return self.side * self.side }
            }
            print(Square().area)
            """
        );

        Assert.Equal(["9"], result.Output);
    }

    [Fact]
    public void A_private_field_is_set_and_guarded_by_its_class()
    {
        RunResult ok = Run(
            """
            class Counter {
                _count = 0
                next() { self._count += 1; return self._count }
            }
            let c = Counter()
            c.next()
            print(c.next())
            """
        );
        RunResult refused = SmoltRunner.RunOnce("class C { _n = 1 }\nprint(C()._n)");

        Assert.Equal(["2"], ok.Output);
        Assert.Contains("'_n' is private to C.", refused.Errors);
    }

    [Fact]
    public void An_error_in_a_field_value_names_the_class_in_the_stack_trace()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.Run("class Bad {\n    n = 1 / nil\n}\nBad()");

        Diagnostic error = smolt.Diagnostics.Single(d => d.Kind == DiagnosticKind.Runtime);
        Assert.Equal(2, error.Line);
        Assert.Equal("Bad (fields)", error.StackTrace[0].Function);
    }

    [Theory]
    [InlineData("class C {\n    n = 1\n    n = 2\n}", "The class already has a field 'n'.")]
    [InlineData(
        "class C {\n    n = 1\n    n() { }\n}",
        "'n' is already a method of C, so it can't be a field too."
    )]
    [InlineData(
        "class C {\n    n = 1\n    n { return 2 }\n}",
        "'n' is already a getter of C, so it can't be a field too."
    )]
    [InlineData(
        "class C {\n    static n = 1\n}",
        "A field can't be static; use a static getter for a class's value."
    )]
    public void Mistakes_are_reported_before_anything_runs(string source, string message)
    {
        RunResult result = SmoltRunner.RunOnce("print(\"ran\")\n" + source);

        Assert.True(result.HasError);
        Assert.Empty(result.Output);
        Assert.Contains(message, result.Errors);
    }

    [Fact]
    public void The_editor_knows_declared_fields()
    {
        string source = Account + "let a = Account(\"Ada\")\na.\n";
        LanguageService service = LanguageService.Create(source);
        int line = source.Replace("\r\n", "\n").Split('\n').Length - 1;

        CompletionResult completions = service.GetCompletions(line, 3);
        string[] labels = completions.Items.Select(i => i.Label).ToArray();
        Assert.Contains("balance", labels);
        Assert.Contains("history", labels);
        Assert.Contains("owner", labels);

        // Hover on the declaration, with its hint.
        Assert.Equal("field Account.owner: string", service.GetHover(2, 6)?.Title);

        // The outline lists the fields first.
        OutlineItem outline = service.GetOutline().Single(i => i.Name == "Account");
        Assert.Equal(
            ["owner", "balance", "history"],
            outline.Children.Take(3).Select(c => c.Name).ToArray()
        );
    }

    [Fact]
    public void The_editor_warns_when_a_fields_value_doesnt_fit_its_hint()
    {
        LanguageService service = LanguageService.Create(
            "class C {\n    name: string = 5\n    count: number = 0\n}\n"
        );

        Diagnostic warning = Assert.Single(service.GetNameDiagnostics());
        Assert.True(warning.IsWarning);
        Assert.Equal(
            (2, "'name' is hinted string, but is given a number."),
            (warning.Line, warning.Message)
        );
    }

    [Fact]
    public void Go_to_definition_and_references_find_the_declaration()
    {
        string source = Account + "let a = Account(\"Ada\")\nprint(a.balance)\n";
        LanguageService service = LanguageService.Create(source);
        int line = source.Replace("\r\n", "\n").Split('\n').Length - 1;

        Assert.Equal(new SourceLocation(3, 5, 7), service.GetDefinition(line, 10));
        Assert.Equal(3, service.FindReferences(3, 6).Count);
    }

    [Fact]
    public void The_formatter_keeps_fields()
    {
        string source = Account.Replace("\r\n", "\n");

        Assert.Equal(source, Formatter.Format(source));
    }
}
