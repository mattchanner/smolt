using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>"{ name, email: e, ...rest } = user": destructuring a map or instance into targets that exist.</summary>
public class MapDestructuringAssignmentTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.Equal("", result.Errors);
        return result.Output;
    }

    [Fact]
    public void Keys_are_assigned_to_names_renamed_targets_and_a_rest_map()
    {
        string[] output = Run(
            """
            let name = nil
            let e = nil
            let rest = nil
            { name, email: e, ...rest } = { name: "Ada", email: "ada@x", age: 36 }
            print(name, e, rest)
            """
        );

        Assert.Equal(["Ada ada@x Map {\"age\": 36}"], output);
    }

    [Fact]
    public void An_instance_gives_its_fields_and_targets_may_be_fields_or_items()
    {
        string[] output = Run(
            """
            class Point {
                init(x, y) {
                    self.x = x
                    self.y = y
                }
            }
            let x = 0
            let box = { y: 0 }
            let ys = [0]
            { x, y: box.y } = Point(3, 4)
            { y: ys[0] } = Point(5, 6)
            print(x, box.y, ys)
            """
        );

        Assert.Equal(["3 4 [6]"], output);
    }

    [Fact]
    public void A_missing_key_gives_nil_and_underscore_skips()
    {
        Assert.Equal(
            ["nil 2"],
            Run("let a = 1\nlet b = 0\n{ a, b, c: _ } = { b: 2, c: 3 }\nprint(a, b)")
        );
    }

    [Fact]
    public void It_works_inside_functions_and_blocks_still_parse()
    {
        string[] output = Run(
            """
            fun f() {
                let a = nil
                { a } = { a: 5 }
                return a
            }
            {
                let inner = 1
                print(inner)
            }
            print(f())
            """
        );

        Assert.Equal(["1", "5"], output);
    }

    [Fact]
    public void A_value_that_isnt_a_map_or_instance_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce("let a = 1\n{ a } = [1]");

        Assert.Contains("Expected a map or an instance to unpack but got a list.", result.Errors);
    }

    [Fact]
    public void A_constant_target_is_refused()
    {
        RunResult result = SmoltRunner.RunOnce("const a = 1\n{ a } = { a: 2 }");

        Assert.Contains("'a' is a constant, so it can't be assigned.", result.Errors);
    }

    [Fact]
    public void The_editor_reports_nothing_for_a_renamed_key()
    {
        LanguageService service = LanguageService.Create(
            "let e = nil\n{ email: e } = { email: \"a\" }\nprint(e)"
        );

        Assert.Empty(service.Analysis.Diagnostics);
        Assert.Empty(service.GetNameDiagnostics());
    }
}
