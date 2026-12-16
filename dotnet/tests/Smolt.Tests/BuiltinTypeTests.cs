using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>`x is number`, `x is nil` and the pattern `number n`: built-in types where a class may go.</summary>
public class BuiltinTypeTests
{
    private static string Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.Equal("", result.Errors);
        return string.Join("\n", result.Output);
    }

    [Theory]
    [InlineData("3 is number", "true")]
    [InlineData("\"3\" is number", "false")]
    [InlineData("nil is number", "false")]
    [InlineData("\"a\" is string", "true")]
    [InlineData("true is boolean", "true")]
    [InlineData("[1] is list", "true")]
    [InlineData("{} is list", "false")]
    [InlineData("{} is map", "true")]
    [InlineData("Set() is set", "true")]
    [InlineData("print is function", "true")]
    [InlineData("((x) => x) is function", "true")]
    [InlineData("nil is nil", "true")]
    [InlineData("0 is nil", "false")]
    [InlineData("nil is any", "true")]
    [InlineData("3 is number and 3 > 2", "true")]
    public void Is_takes_a_built_in_type(string expression, string expected)
    {
        Assert.Equal(expected, Run($"print({expression})"));
    }

    [Fact]
    public void A_variable_named_like_a_type_doesnt_change_what_is_means()
    {
        Assert.Equal("true", Run("let list = 5\nprint([1] is list)"));
    }

    [Fact]
    public void A_generator_is_a_generator()
    {
        Assert.Equal(
            "true false",
            Run("fun count() {\n    yield 1\n}\nprint(count() is generator, [1] is generator)")
        );
    }

    [Fact]
    public void A_pattern_can_name_a_built_in_type()
    {
        const string source = """
            fun describe(x) {
                return match (x) {
                    number n => "number ${n}",
                    string s => "string ${s}",
                    list xs => "list of ${xs.count}",
                    nil => "nothing",
                    _ => "other"
                }
            }
            print(describe(1), describe("a"), describe([1, 2]), describe(nil), describe({}))
            """;

        Assert.Equal("number 1 string a list of 2 nothing other", Run(source));
    }

    [Fact]
    public void Classes_still_work_on_the_right_of_is()
    {
        Assert.Equal("true false", Run("class A {}\nclass B {}\nprint(A() is A, A() is B)"));
    }

    [Fact]
    public void The_editor_doesnt_report_a_built_in_type_as_undeclared()
    {
        LanguageService service = LanguageService.Create(
            "let x = 1\nprint(x is number, x is nil)\nmatch (x) {\n    string s => print(s)\n    _ => print(x)\n}"
        );

        Assert.Empty(service.Analysis.Diagnostics);
        Assert.Empty(service.GetNameDiagnostics());
    }
}
