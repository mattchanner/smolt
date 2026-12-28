using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>
/// Local functions calling ones declared after them, 'else' on the same line, list pop(),
/// Math.double and the case-only spelling hint.
/// </summary>
public class SmootherEdgesTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.Equal("", result.Errors);
        return result.Output;
    }

    private static string Error(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.True(result.HasError || result.HasRuntimeError);
        return result.Errors;
    }

    private const string LaterLocal = """
        fun outer(n) {
            fun isEven(k) {
                return k == 0 ? true : isOdd(k - 1)
            }
            let start = n
            fun isOdd(k) {
                return k == 0 ? false : isEven(k - 1)
            }
            return isEven(start)
        }
        print(outer(10), outer(7))
        """;

    [Fact]
    public void A_local_function_may_call_one_declared_after_it()
    {
        Assert.Equal(["true false"], Run(LaterLocal));
    }

    [Fact]
    public void The_editor_finds_a_local_function_declared_after_its_use()
    {
        LanguageService service = LanguageService.Create(LaterLocal);
        Assert.Empty(service.Analysis.Diagnostics);
        Assert.Empty(service.GetNameDiagnostics());

        // Go to definition from the call in isEven finds isOdd's declaration.
        SourceLocation? definition = service.GetDefinition(3, 33);
        Assert.Equal(6, definition?.Line);
    }

    [Fact]
    public void A_local_function_called_before_its_declaration_runs_is_still_unset()
    {
        string errors = Error(
            """
            fun outer() {
                let found = later()
                fun later() {
                    return 1
                }
            }
            outer()
            """
        );

        Assert.Contains("can be called, not nil", errors);
    }

    [Fact]
    public void A_local_function_and_a_variable_of_one_name_still_clash()
    {
        string errors = Error(
            """
            fun outer() {
                let twice = 1
                fun twice() {
                    return 2
                }
            }
            """
        );

        Assert.Contains("already exists in this scope", errors);
    }

    [Fact]
    public void An_else_may_follow_its_if_on_the_same_line()
    {
        Assert.Equal(
            ["big", "small", "2"],
            Run(
                """
                fun size(x) {
                    if (x > 3) return "big" else return "small"
                }
                print(size(5))
                print(size(1))
                let n = 0
                if (n > 0) n = 1 else n = 2
                print(n)
                """
            )
        );
    }

    [Fact]
    public void An_else_with_no_if_is_still_an_error()
    {
        Assert.Contains("else", Error("let x = 1 else print(2)"));
    }

    [Fact]
    public void The_formatter_keeps_an_else_on_its_line()
    {
        const string source = "if (x > 3) print(\"big\") else print(\"small\")\n";
        Assert.Equal(source, Formatter.Format(source));
    }

    [Fact]
    public void Pop_removes_and_returns_the_last_item()
    {
        Assert.Equal(
            ["3 [1, 2]", "Can't pop from an empty list. index"],
            Run(
                """
                let stack = [1, 2, 3]
                print(stack.pop(), stack)
                try {
                    [].pop()
                } catch (e: Error) {
                    print(e.message, e.kind)
                }
                """
            )
        );
    }

    [Fact]
    public void Math_double_rounds_as_floating_point_does()
    {
        Assert.Equal(["0.30000000000000004 0.3"], Run("print(Math.double(0.1) + 0.2, 0.1 + 0.2)"));
    }

    [Fact]
    public void A_member_spelled_in_the_wrong_case_says_how_it_is_spelled()
    {
        Assert.Contains("Math has no 'Sqrt': it's spelled 'sqrt'.", Error("print(Math.Sqrt(4))"));
    }
}
