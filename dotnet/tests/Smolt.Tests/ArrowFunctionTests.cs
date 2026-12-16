using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Arrow functions: (a, b) => a + b, x => x * 2, () => 1, and (x) => { ... }.</summary>
public class ArrowFunctionTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError, result.Errors);
        return result.Output;
    }

    [Fact]
    public void Expression_body_returns_its_value()
    {
        Assert.Equal(["14"], Run("let twice = (x) => x * 2; print(twice(7));"));
    }

    [Fact]
    public void Several_parameters()
    {
        Assert.Equal(["5"], Run("let add = (a, b) => a + b; print(add(2, 3));"));
    }

    [Fact]
    public void No_parameters()
    {
        Assert.Equal(["42"], Run("let answer = () => 42; print(answer());"));
    }

    [Fact]
    public void One_parameter_without_parentheses()
    {
        Assert.Equal(["9"], Run("let square = x => x * x; print(square(3));"));
    }

    [Fact]
    public void Block_body_uses_return()
    {
        Assert.Equal(
            ["big", "small"],
            Run(
                """
                let size = (n) => {
                  if (n > 10) return "big";
                  return "small";
                };
                print(size(50));
                print(size(1));
                """
            )
        );
    }

    [Fact]
    public void Block_body_without_return_gives_nil()
    {
        Assert.Equal(["hi", "nil"], Run("let f = () => { print(\"hi\"); }; print(f());"));
    }

    [Fact]
    public void Arrow_functions_as_arguments_stop_at_the_comma()
    {
        Assert.Equal(
            ["10"],
            Run(
                """
                fun apply(f, value) { return f(value); }
                print(apply((x) => x * 2, 5));
                """
            )
        );
    }

    [Fact]
    public void Arrow_functions_capture_variables_and_can_return_arrow_functions()
    {
        Assert.Equal(
            ["8", "3"],
            Run(
                """
                let adder = (a) => (b) => a + b;
                let addFive = adder(5);
                print(addFive(3));

                let count = 0;
                let bump = () => count = count + 1;
                bump(); bump();
                print(bump());
                """
            )
        );
    }

    [Fact]
    public void Immediately_called_arrow_function()
    {
        Assert.Equal(["6"], Run("print(((x) => x * 3)(2));"));
    }

    [Fact]
    public void Arrow_functions_print_like_lambdas()
    {
        Assert.Equal(["<lambda>"], Run("print((x) => x);"));
    }

    [Fact]
    public void Self_inside_an_arrow_function_is_the_enclosing_instance()
    {
        Assert.Equal(
            ["Box"],
            Run(
                """
                class Box {
                  init() { self.name = "Box"; }
                  namer() { return () => self.name; }
                }
                print(Box().namer()());
                """
            )
        );
    }

    [Fact]
    public void Parentheses_still_group_expressions()
    {
        Assert.Equal(
            ["9", "4", "true"],
            Run(
                """
                let x = 4;
                print((1 + 2) * 3);
                print(x);
                print((x) == 4);
                """
            )
        );
    }

    [Fact]
    public void The_old_lambda_keyword_is_an_error_but_the_script_still_parses()
    {
        RunResult result = SmoltRunner.RunOnce(
            "let f = lambda (x) { return x + 1; }; print(f(3));"
        );

        Assert.Contains("'lambda' is gone: write an arrow function", result.Errors);
        Assert.Empty(result.Output);
    }

    [Fact]
    public void Arrow_with_a_non_name_parameter_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce("let f = (1) => 2;");

        Assert.True(result.HasError);
    }

    [Fact]
    public void Arrow_with_no_body_yet_keeps_the_variable()
    {
        AnalysisResult analysis = SmoltLang.Analyze("let f = (x) =>\nwhile (false) {}");

        Assert.Equal(
            ["[line 2] Error at 'while': Expect expression."],
            analysis.Diagnostics.Select(d => d.ToString())
        );
        Assert.Equal(["f"], analysis.Symbols!.Global.Symbols.Select(s => s.Name));
    }

    [Fact]
    public void Return_outside_a_function_is_still_an_error_after_an_arrow_function()
    {
        RunResult result = SmoltRunner.RunOnce("let f = (x) => x; return 1;");

        Assert.Contains("Can't return from top-level code.", result.Errors);
    }

    // ---- Tooling ----

    [Fact]
    public void Signature_help_for_an_arrow_function_variable()
    {
        LanguageService service = LanguageService.Create("let add = (x, y) => x + y;\nadd(");

        Assert.Equal("add(x, y)", service.GetSignatureHelp(2, 5)?.Signatures.Single().Label);
    }

    [Fact]
    public void Arrow_parameters_complete_and_resolve_in_the_body()
    {
        LanguageService service = LanguageService.Create("let f = (item) => item;");

        Assert.Contains(service.GetCompletions(1, 19).Items, i =>
            i.Label == "item" && i.Kind == CompletionKind.Parameter
        );
        Assert.Equal(new SourceLocation(1, 10, 4), service.GetDefinition(1, 20));
    }

    [Fact]
    public void Single_parameter_arrow_resolves_its_parameter()
    {
        LanguageService service = LanguageService.Create("let f = item => item;");

        Assert.Equal(new SourceLocation(1, 9, 4), service.GetDefinition(1, 17));
    }
}
