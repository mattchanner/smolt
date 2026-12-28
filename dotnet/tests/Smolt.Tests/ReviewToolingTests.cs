using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>The editor's side of error classes and new patterns, and its unused and unreachable code warnings.</summary>
public class ReviewToolingTests
{
    private static string[] Problems(string source)
    {
        LanguageService service = LanguageService.Create(source);
        return
        [
            .. service
                .Analysis.Diagnostics.Concat(service.GetNameDiagnostics())
                .Select(d => $"{d.Line}:{d.Column}+{d.Length} {d.Message}"),
        ];
    }

    [Fact]
    public void An_error_class_has_the_members_of_Error()
    {
        const string source = """
            class Mine < Error {
                init(message) {
                    base.init(message)
                }
                more() { return self.message }
            }
            let e = Mine("x")
            e.
            """;
        LanguageService service = LanguageService.Create(source);
        string[] labels = [.. service.GetCompletions(8, 3).Items.Select(c => c.Label)];
        Assert.Superset(
            new HashSet<string> { "message", "kind", "cause", "line", "stack", "more" },
            labels.ToHashSet()
        );
        Assert.Contains("What went wrong.", service.GetHover(5, 26)?.Documentation);
        // Declared in no file there is to open.
        Assert.Null(service.GetDefinition(5, 26));
        Assert.NotNull(service.Rename(5, 26, "text").Error);
    }

    [Fact]
    public void An_error_class_fits_an_Error_hint()
    {
        Assert.Empty(
            Problems(
                """
                class Mine < Error {}
                class Deeper < Mine {}
                fun show(e: Error) { print(e) }
                show(Mine("a"))
                show(Deeper("b"))
                """
            )
        );
        Assert.Equal(
            ["3:6+7 show(e: Error) is given an Other."],
            Problems("class Other {}\nfun show(e: Error) { print(e) }\nshow(Other())")
        );
    }

    [Fact]
    public void Alternatives_cover_an_enum()
    {
        const string source = """
            enum Color { Red, Green, Blue }
            let name = match (Color.Red) {
                Color.Red | Color.Green => "warm"
                Color.Blue => "cold"
            }
            """;
        Assert.Empty(Problems(source));
    }

    [Fact]
    public void Unused_locals_and_imports_are_warned_about()
    {
        string[] problems = Problems(
            """
            import dotnet "System" as sys
            let global = 1
            fun f(unusedParameter) {
                let spare = 1
                const _ignored = 2
                let used = 3
                for (let i = 0; i < 1; i++) {}
                for (let x in [1]) {}
                let [a, b] = [1, 2]
                return () => used
            }
            """
        );
        Assert.Equal(
            ["1:27+3 'sys' isn't used in this file.", "4:9+5 'spare' is never used."],
            problems
        );
    }

    [Fact]
    public void An_import_that_fails_is_not_also_called_unused()
    {
        const string source = "import dotnet \"No.Such.Namespace\" as gone";
        LanguageService service = new(source, SmoltLang.Analyze(source));

        Assert.Single(service.GetImportDiagnostics());
        Assert.Empty(service.GetNameDiagnostics());
    }

    [Fact]
    public void Code_after_a_jump_is_warned_about()
    {
        string[] problems = Problems(
            """
            fun f(x) {
                if (x) {
                    return helper()
                    print("never", x)
                    print("nor this")
                }
                for (let i in [1]) { break; print(i) }
                throw x
                fun helper() {
                    return 1
                }
            }
            """
        );
        Assert.Equal(["4:9+17 This code never runs.", "7:33+8 This code never runs."], problems);
    }

    [Fact]
    public void Unneeded_code_is_marked_so_an_editor_can_fade_it()
    {
        LanguageService service = LanguageService.Create("fun f() {\n    let a = 1\n}");
        Diagnostic problem = Assert.Single(service.GetNameDiagnostics());
        Assert.True(problem is { IsWarning: true, IsUnnecessary: true });
    }

    [Fact]
    public void Patterns_are_formatted()
    {
        Assert.Equal(
            "match (n) {\n    1 | 2 => print(1)\n    >= 90 => print(2)\n    < -1 | > 5 => print(3)\n}\n",
            Formatter.Format(
                "match (n) {\n1|2 => print(1)\n>=90 => print(2)\n< -1| >5 => print(3)\n}\n"
            )
        );
    }
}
