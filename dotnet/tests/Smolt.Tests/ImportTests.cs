namespace Smolt.Tests;

/// <summary>import "file" as name: other scripts run once, with their own globals.</summary>
public sealed class ImportTests : IDisposable
{
    private readonly string folder = Path.Combine(
        AppContext.BaseDirectory,
        "import-tests",
        Guid.NewGuid().ToString("N")
    );

    public ImportTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private void Write(string name, string source)
    {
        string path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, source.Replace("\r\n", "\n"));
    }

    private RunResult Run(string source)
    {
        SmoltRunner runner = new();
        runner.Smolt.BaseDirectory = folder;
        return runner.Run(source);
    }

    [Fact]
    public void A_match_pattern_can_name_a_class_in_a_module()
    {
        Write(
            "errors.smolt",
            """
            class ApiError { init(status) { self.status = status; } }
            class NotFound < ApiError { init() { base.init(404); } }
            """
        );

        RunResult result = Run(
            """
            import "errors.smolt" as errors;
            fun describe(e) {
              return match (e) {
                errors.NotFound _ => "not found",
                errors.ApiError err if err.status >= 500 => "server error ${err.status}",
                errors.ApiError err => "error ${err.status}",
                _ => "not an error"
              }
            }
            print(describe(errors.NotFound()));
            print(describe(errors.ApiError(503)));
            print(describe(errors.ApiError(400)));
            print(describe(5));
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["not found", "server error 503", "error 400", "not an error"], result.Output);
    }

    [Fact]
    public void A_module_name_with_nothing_after_it_in_a_pattern_is_a_value()
    {
        Write("limits.smolt", "let max = 10");

        RunResult result = Run(
            """
            import "limits.smolt" as limits;
            print(match (10) { limits.max => "max", _ => "other" })
            print(match (9) { limits.max => "max", _ => "other" })
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["max", "other"], result.Output);
    }

    [Fact]
    public void An_imported_file_is_reached_through_its_name()
    {
        Write(
            "shapes.smolt",
            """
            let sides = 4;
            fun square(n) { return n * n; }
            class Circle {
              init(r) { self.r = r; }
              area { return 3 * self.r ** 2; }
            }
            """
        );

        RunResult result = Run(
            """
            import "shapes.smolt" as shapes;
            print(shapes.sides);
            print(shapes.square(3));
            print(shapes.Circle(2).area);
            print(shapes);
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["4", "9", "12", "<module shapes>"], result.Output);
    }

    [Fact]
    public void Imported_functions_use_their_own_file_globals()
    {
        Write(
            "counter.smolt",
            """
            let count = 0;
            fun next() { count += 1; return count; }
            let bump = () => count += 10;
            """
        );

        RunResult result = Run(
            """
            let count = 100;
            import "counter.smolt" as counter;
            counter.next();
            counter.bump();
            print(counter.next());
            print(count);
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["12", "100"], result.Output);
    }

    [Fact]
    public void A_file_runs_once_however_often_it_is_imported()
    {
        Write(
            "log.smolt",
            """
            print("loading log");
            let entries = [];
            """
        );
        Write(
            "a.smolt",
            """
            import "log.smolt" as log;
            log.entries.add("a");
            """
        );

        RunResult result = Run(
            """
            import "log.smolt" as log;
            import "a.smolt" as a;
            import "log.smolt" as again;
            print(log.entries);
            print(again.entries);
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["loading log", "[\"a\"]", "[\"a\"]"], result.Output);
    }

    [Fact]
    public void Paths_are_relative_to_the_importing_file()
    {
        Write(
            "lib/geometry.smolt",
            """
            import "units.smolt" as units;
            fun describe(n) { return str(n) + units.suffix; }
            """
        );
        Write("lib/units.smolt", """let suffix = " cm";""");

        RunResult result = Run(
            """
            import "lib/geometry.smolt" as geometry;
            print(geometry.describe(5));
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["5 cm"], result.Output);
    }

    [Fact]
    public void A_missing_member_names_the_module()
    {
        Write("empty.smolt", "let x = 1;");

        RunResult result = Run(
            """
            import "empty.smolt" as empty;
            print(empty.y);
            """
        );

        Assert.Contains("The module 'empty' has no 'y'.", result.Errors);
    }

    [Fact]
    public void Names_starting_with_an_underscore_are_private_to_the_module()
    {
        Write(
            "money.smolt",
            """
            let _rate = 1.2
            fun _round(n) { return n.round(2) }
            fun convert(n) { return _round(n * _rate) }
            """
        );

        RunResult result = Run(
            """
            import "money.smolt" as money
            print(money.convert(10))
            print(dir(money))
            help(money)
            print(money._rate)
            """
        );

        Assert.Equal("12", result.Output[0]);
        Assert.Equal("[\"convert\"]", result.Output[1]);
        Assert.DoesNotContain(result.Output, line =>
            line.Contains("_round") || line.Contains("_rate")
        );
        Assert.Contains("'_rate' is private to the module 'money'.", result.Errors);
        Assert.Contains("[line 5]", result.Errors);
    }

    [Fact]
    public void Built_ins_are_not_members()
    {
        Write("empty.smolt", "let x = 1;");

        RunResult result = Run(
            """
            import "empty.smolt" as empty;
            print(empty.str);
            """
        );

        Assert.Contains("The module 'empty' has no 'str'.", result.Errors);
    }

    [Fact]
    public void A_missing_file_is_a_runtime_error_at_the_path()
    {
        RunResult result = Run(
            """
            import "nowhere.smolt" as nowhere;
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Can't find the module 'nowhere.smolt'.", result.Errors);
        Assert.Contains("[line 1]", result.Errors);
        Assert.Contains(
            "Can't read 'lib/nowhere.smolt'",
            Run("""import "lib/nowhere.smolt" as nowhere;""").Errors
        );
    }

    [Fact]
    public void Errors_in_an_imported_file_name_the_file()
    {
        Write(
            "broken.smolt",
            """
            let a = 1;
            let b = ;
            """
        );

        SmoltRunner runner = new();
        runner.Smolt.BaseDirectory = folder;
        RunResult result = runner.Run(
            """
            print("before");
            import "broken.smolt" as broken;
            """
        );

        Assert.Equal(["before"], result.Output);
        Assert.Contains("[broken.smolt line 2] Error at ';': Expect expression.", result.Errors);
        Assert.Contains(
            "'broken.smolt' has errors, so it can't be imported.\n[line 2]",
            result.Errors.Replace("\r\n", "\n")
        );
        Diagnostic syntax = runner.Smolt.Diagnostics.First();
        Assert.Equal(Path.Combine(folder, "broken.smolt"), syntax.File);
        Assert.Equal(2, syntax.Line);
    }

    [Fact]
    public void Runtime_errors_in_imported_code_name_the_file()
    {
        Write(
            "maths.smolt",
            """
            fun half(n) {
              return n / 2;
            }
            """
        );

        SmoltRunner runner = new();
        runner.Smolt.BaseDirectory = folder;
        RunResult result = runner.Run(
            """
            import "maths.smolt" as maths;
            print(maths.half("ten"));
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("[maths.smolt line 2]", result.Errors);
        Assert.Equal(Path.Combine(folder, "maths.smolt"), runner.Smolt.Diagnostics.Single().File);
    }

    [Fact]
    public void Files_that_import_each_other_are_an_error()
    {
        Write("a.smolt", """import "b.smolt" as b;""");
        Write("b.smolt", """import "a.smolt" as a;""");

        RunResult result = Run("""import "a.smolt" as a;""");

        Assert.Contains(
            "These files import each other: a.smolt imports b.smolt imports a.smolt.",
            result.Errors
        );
    }

    [Fact]
    public void Errors_from_an_import_can_be_caught()
    {
        Write("thrower.smolt", """fun fail() { throw "from the module"; }""");

        RunResult result = Run(
            """
            import "thrower.smolt" as thrower;
            try { thrower.fail(); } catch (e) { print(e); }
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["from the module"], result.Output);
    }

    [Fact]
    public void Imports_must_be_at_the_top_level_and_need_a_name()
    {
        Assert.Contains(
            "Error at 'import': An import must be at the top level of a script.",
            Run("""fun f() { import "x.smolt" as x; }""").Errors
        );
        Assert.Contains(
            "Error at ';': Expect 'as' and a name after the file name.",
            Run("""import "x.smolt";""").Errors
        );
        Assert.Contains(
            "Error at 'x': Expect a file name in quotes after 'import'.",
            Run("""import x as y;""").Errors
        );
    }

    [Fact]
    public void An_edited_file_is_read_again_on_the_next_run()
    {
        SmoltRunner runner = new();
        runner.Smolt.BaseDirectory = folder;

        Write("value.smolt", "let n = 1;");
        Assert.Equal(
            ["1"],
            runner.Run("""import "value.smolt" as value; print(value.n);""").Output
        );

        Write("value.smolt", "let n = 2;");
        Assert.Equal(
            ["2"],
            runner.Run("""import "value.smolt" as value; print(value.n);""").Output
        );
    }

    [Fact]
    public void The_variables_panel_shows_a_module_values()
    {
        Write(
            "settings.smolt",
            """
            let volume = 7;
            fun reset() {}
            """
        );

        SmoltRunner runner = new();
        runner.Smolt.BaseDirectory = folder;
        runner.Run("""import "settings.smolt" as settings;""");

        VariableNode settings = runner.Smolt.InspectGlobals().Single();
        Assert.Equal("settings", settings.Name);
        Assert.Equal(["volume = 7"], settings.Children.Select(c => $"{c.Name} = {c.Value}"));
    }

    [Fact]
    public void A_file_imported_in_double_mode_stays_exact_for_a_later_default_host()
    {
        Write("lib.smolt", "fun third() { return 0.1 + 0.2 }\nlet half = 0.5");
        const string source = "import \"lib.smolt\" as lib\nprint(lib.third(), lib.half.isExact())";

        StringWriter doubles = new();
        SmoltLang first = new(doubles, new StringWriter())
        {
            BaseDirectory = folder,
            Numbers = NumberMode.Double,
        };
        first.Run(source);
        Assert.Empty(first.Diagnostics);
        Assert.Equal("0.30000000000000004 false", doubles.ToString().Trim());

        StringWriter exact = new();
        SmoltLang second = new(exact, new StringWriter()) { BaseDirectory = folder };
        second.Run(source);
        Assert.Empty(second.Diagnostics);
        Assert.Equal("0.3 true", exact.ToString().Trim());
    }
}
