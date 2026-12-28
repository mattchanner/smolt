using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Problems the editor can fix: misspelt names, missing closers and the like.</summary>
public class QuickFixTests
{
    private static LanguageService Service(string source) =>
        LanguageService.Create(source.Replace("\r\n", "\n"));

    /// <summary>Every problem in the script: the parser's and resolver's, then undeclared names.</summary>
    private static IReadOnlyList<Diagnostic> Problems(LanguageService service) =>
        [.. service.Analysis.Diagnostics, .. service.GetNameDiagnostics()];

    private static string[] FixTitles(string source)
    {
        LanguageService service = Service(source);
        return Problems(service).SelectMany(service.GetFixes).Select(f => f.Title).ToArray();
    }

    /// <summary>The script after applying the first fix for its first problem.</summary>
    private static string Fixed(string source)
    {
        LanguageService service = Service(source);
        CodeFix fix = Problems(service).SelectMany(service.GetFixes).First();
        return Apply(source.Replace("\r\n", "\n"), fix);
    }

    private static string Apply(string source, CodeFix fix)
    {
        List<string> lines = source.Split('\n').ToList();
        foreach (
            TextEdit edit in fix
                .Edits.OrderByDescending(e => e.Line)
                .ThenByDescending(e => e.Column)
        )
        {
            string line = lines[edit.Line - 1];
            lines[edit.Line - 1] =
                line[..(edit.Column - 1)] + edit.NewText + line[(edit.Column - 1 + edit.Length)..];
        }

        return string.Join("\n", lines);
    }

    [Fact]
    public void Undeclared_names_are_reported()
    {
        LanguageService service = Service(
            """
            let count = 1;
            print(cuont);
            fun f(n) { return n + missing; }
            print(later);
            let later = 2;
            """
        );

        Assert.Equal(
            [
                "[line 2] Error: 'cuont' isn't declared anywhere.",
                "[line 3] Error: 'missing' isn't declared anywhere.",
            ],
            service.GetNameDiagnostics().Select(d => d.ToString())
        );
    }

    [Fact]
    public void Declared_names_of_every_kind_are_not_reported()
    {
        LanguageService service = Service(
            """
            import "shapes.smolt" as shapes;
            class Shape { static make() { return self(); } area { return 0; } }
            class Circle < Shape { init(r) { base.init(); self.r = r; } }
            let [a, b] = [1, 2];
            for (let x in range(3)) print(x);
            try { throw 1; } catch (e) { print(e); }
            match (Circle(1)) { Circle c => print(c.r); _ => print(a + b); }
            let twice = (n, m = n) => n * m;
            print(str(twice(2)) + clock(), shapes);
            """
        );

        Assert.Empty(service.GetNameDiagnostics());
    }

    [Fact]
    public void Nothing_is_reported_while_the_script_has_syntax_errors()
    {
        Assert.Empty(Service("print(missing)\nlet = ;").GetNameDiagnostics());
    }

    [Fact]
    public void A_misspelt_name_offers_the_close_names_in_scope()
    {
        Assert.Equal(
            ["Change to 'count'", "Change to 'counts'"],
            FixTitles(
                """
                let count = 1;
                let counts = [];
                let total = 0;
                print(cuont);
                """
            )
        );
        Assert.Equal("let count = 1;\nprint(count);", Fixed("let count = 1;\nprint(cuont);"));
    }

    [Fact]
    public void Built_ins_and_locals_are_suggested_but_later_locals_are_not()
    {
        Assert.Equal(["Change to 'clock'"], FixTitles("print(clokc());"));
        Assert.Equal(["Change to 'value'"], FixTitles("fun f(value) { print(valeu); }"));
        Assert.Empty(FixTitles("fun f() { print(valeu); let value = 1; }"));
    }

    [Theory]
    [InlineData("print x", "print(x)")]
    [InlineData("let x = 1\nprint x + 1 // total", "let x = 1\nprint(x + 1) // total")]
    [InlineData("print   \"a ${1 + 2} b\";", "print(\"a ${1 + 2} b\");")]
    [InlineData("print (a) + 1", "print((a) + 1)")]
    [InlineData("if (x) print [1,\n    2]", "if (x) print([1,\n    2])")]
    [InlineData("print \"one\n  two\"", "print(\"one\n  two\")")]
    public void The_old_print_statement_is_an_error_fixed_by_a_call(string source, string expected)
    {
        LanguageService service = Service(source);
        Diagnostic error = Assert.Single(service.Analysis.Diagnostics);

        Assert.False(error.IsWarning);
        Assert.Equal("print is a function: write print(x).", error.Message);
        Assert.Equal(["Write print(...)"], service.GetFixes(error).Select(f => f.Title));
        Assert.Equal(expected, Fixed(source));
    }

    [Theory]
    [InlineData("let f = lambda (x) { return x + 1 }", "let f = (x) => { return x + 1 }")]
    [InlineData("let f = lambda () {\n    return 1\n}", "let f = () => {\n    return 1\n}")]
    [InlineData(
        "let f = lambda(a, b = 2) { return a + b }",
        "let f = (a, b = 2) => { return a + b }"
    )]
    [InlineData(
        "let f = lambda (s: string): string { return s }",
        "let f = (s: string): string => { return s }"
    )]
    [InlineData("xs.map(lambda (x) { return x * 2 })", "xs.map((x) => { return x * 2 })")]
    public void The_old_lambda_is_an_error_fixed_by_an_arrow(string source, string expected)
    {
        LanguageService service = Service(source);
        Diagnostic error = Assert.Single(service.Analysis.Diagnostics);

        Assert.False(error.IsWarning);
        Assert.Equal("'lambda' is gone: write an arrow function, (x) => { ... }.", error.Message);
        Assert.Equal(["Write an arrow function"], service.GetFixes(error).Select(f => f.Title));
        Assert.Equal(expected, Fixed(source));
    }

    [Fact]
    public void The_old_lambda_doesnt_hide_other_problems()
    {
        LanguageService service = Service("let f = lambda (x) { return cuont }");

        Assert.Equal(
            ["'cuont' isn't declared anywhere."],
            service.GetNameDiagnostics().Select(d => d.Message)
        );
    }

    [Theory]
    [InlineData("let lambda = 2\nprint(lambda)")]
    [InlineData("fun lambda(x) {\n    return x\n}\nprint(lambda(1))")]
    public void Lambda_is_an_ordinary_name_now(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);

        Assert.Equal("", result.Errors);
    }

    [Fact]
    public void The_old_print_statement_doesnt_hide_other_problems()
    {
        LanguageService service = Service("print cuont");

        Assert.Equal(
            ["'cuont' isn't declared anywhere."],
            service.GetNameDiagnostics().Select(d => d.Message)
        );
    }

    [Fact]
    public void Missing_semicolons_between_statements_on_one_line_and_closers_are_added()
    {
        Assert.Equal("let a = 1; print(a);", Fixed("let a = 1 print(a);"));
        Assert.Equal("let m = max(1, 2);", Fixed("let m = max(1, 2;"));
        Assert.Equal("let xs = [1, 2];", Fixed("let xs = [1, 2;"));
    }

    [Fact]
    public void An_unclosed_brace_is_closed_after_its_block()
    {
        Assert.Equal(
            """
            fun f() {
              print(1);
              print(2);
            }
            print(3);
            """.Replace("\r\n", "\n"),
            Fixed(
                """
                fun f() {
                  print(1);
                  print(2);
                print(3);
                """
            )
        );
    }

    [Fact]
    public void Fun_before_a_method_is_removed()
    {
        Assert.Equal(
            "class A { area() { return 1; } }",
            Fixed("class A { fun area() { return 1; } }")
        );
    }

    [Fact]
    public void A_missing_module_member_offers_the_module_names()
    {
        string folder = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "smolt-fix"));
        ImportedFiles imports = new(path =>
            path == Path.Combine(folder, "shapes.smolt") ? "fun square(n) { return n * n; }" : null
        );
        LanguageService service = LanguageService.Create(
            "import \"shapes.smolt\" as shapes;\nprint(shapes.sqaure(2));",
            Path.Combine(folder, "main.smolt"),
            imports
        );

        Diagnostic missing = Assert.Single(service.GetNameDiagnostics());
        Assert.Equal("The module 'shapes' has no 'sqaure'.", missing.Message);
        Assert.Equal(["Change to 'square'"], service.GetFixes(missing).Select(f => f.Title));
    }

    [Fact]
    public void A_private_module_member_is_reported_and_not_offered()
    {
        string folder = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "smolt-fix"));
        ImportedFiles imports = new(path =>
            path == Path.Combine(folder, "shapes.smolt")
                ? "fun _sqaure(n) { return n * n; }\nfun square(n) { return _sqaure(n); }"
                : null
        );
        string main = Path.Combine(folder, "main.smolt");
        LanguageService service = LanguageService.Create(
            "import \"shapes.smolt\" as shapes;\nprint(shapes._sqaure(2));",
            main,
            imports
        );

        Diagnostic hidden = Assert.Single(service.GetNameDiagnostics());
        Assert.Equal("'_sqaure' is private to the module 'shapes'.", hidden.Message);

        LanguageService typing = LanguageService.Create(
            "import \"shapes.smolt\" as shapes;\nshapes.",
            main,
            imports
        );
        Assert.Equal(["square"], typing.GetCompletions(2, 8).Items.Select(i => i.Label));
    }

    [Fact]
    public void A_misspelt_enum_member_offers_the_members()
    {
        Assert.Equal(
            "enum Status { Pending, Shipped }\nprint(Status.Shipped)",
            Fixed("enum Status { Pending, Shipped }\nprint(Status.Shiped)")
        );
        Assert.Empty(FixTitles("enum Status { Pending, Shipped }\nprint(Status.Lost)"));
    }

    [Fact]
    public void Problems_without_a_fix_offer_none()
    {
        Assert.Empty(FixTitles("print(xyzzy);"));
        Assert.Empty(FixTitles("return 1;"));
    }
}
