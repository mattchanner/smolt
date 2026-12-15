using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>The pipeline operator: x |> f is f(x), and x |> f(a, b) is f(x, a, b).</summary>
public class PipelineTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private const string Helpers = """
        fun double(x) { return x * 2; }
        fun add(x, y) { return x + y; }
        fun between(x, low, high) { return x >= low and x <= high; }

        """;

    [Fact]
    public void Pipes_a_value_into_a_function()
    {
        Assert.Equal(["10"], Run(Helpers + "print(5 |> double);"));
    }

    [Fact]
    public void The_value_becomes_the_first_argument()
    {
        Assert.Equal(
            ["8", "true"],
            Run(Helpers + "print(5 |> add(3)); print(5 |> between(1, 10));")
        );
    }

    [Fact]
    public void Pipes_chain_left_to_right()
    {
        Assert.Equal(["26"], Run(Helpers + "print(3 |> add(10) |> double);"));
    }

    [Fact]
    public void Pipes_can_span_lines()
    {
        Assert.Equal(
            ["[\"7\"]"],
            Run(Helpers + "let s = \"3.5\"\n  |> num\n  |> double\n  |> str;\nprint([s]);")
        );
    }

    [Fact]
    public void Everything_left_of_the_pipe_is_piped()
    {
        Assert.Equal(
            ["14", "6"],
            Run(Helpers + "print(3 + 4 |> double); print(nil or 3 |> double);")
        );
    }

    [Fact]
    public void Works_with_built_ins_lambdas_and_methods()
    {
        string[] output = Run(
            """
            let shout = (s) => s.upper() + "!";
            class Fmt { wrap(s, l, r) { return l + s + r; } }
            let fmt = Fmt();
            print("hi" |> shout);
            print("42" |> num);
            print("x" |> fmt.wrap("<", ">"));
            print([3, 1, 2] |> Set |> type);
            """
        );

        Assert.Equal(["HI!", "42", "<x>", "set"], output);
    }

    [Fact]
    public void Works_with_a_call_that_returns_a_function()
    {
        Assert.Equal(["7"], Run("fun adder(n) { return (x) => x + n; } print(4 |> adder(3)());"));
    }

    [Fact]
    public void An_inline_lambda_in_parentheses()
    {
        Assert.Equal(["9"], Run("print(3 |> ((x) => x * x));"));
    }

    [Fact]
    public void Each_step_runs_once_in_order()
    {
        string[] output = Run(
            """
            fun trace(x, label) { print(label); return x; }
            let v = 1 |> trace("a") |> trace("b");
            print(v);
            """
        );

        Assert.Equal(["a", "b", "1"], output);
    }

    [Fact]
    public void Wrong_argument_count_counts_the_piped_value()
    {
        RunResult result = SmoltRunner.RunOnce(Helpers + "print(5 |> double(1));");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Expected 1 arguments but got 2.", result.Errors);
    }

    [Fact]
    public void Piping_into_something_that_is_not_a_function_is_a_runtime_error()
    {
        RunResult result = SmoltRunner.RunOnce("let n = 3;\nprint(1 |> n);");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("[line 2]", result.Errors);
        Assert.Contains("Only functions and classes can be called, not a number.", result.Errors);
    }

    [Fact]
    public void A_missing_target_is_a_syntax_error()
    {
        RunResult result = SmoltRunner.RunOnce("print(1 |>);");

        Assert.True(result.HasError);
        Assert.Contains("Expect expression", result.Errors);
    }

    [Fact]
    public void A_bare_bar_is_bitwise_or_not_a_pipe()
    {
        RunResult result = SmoltRunner.RunOnce("print(5 | 2);");

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["7"], result.Output);
    }

    [Fact]
    public void A_pipe_result_cannot_be_assigned_to()
    {
        RunResult result = SmoltRunner.RunOnce(Helpers + "1 |> double = 3;");

        Assert.True(result.HasError);
        Assert.Contains("Invalid assignment target.", result.Errors);
    }

    // ---- Tooling ----

    private static (LanguageService Service, int Line, int Column) At(string marked)
    {
        // '@' marks the caret, since '|' appears in the code itself.
        int index = marked.IndexOf('@');
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        return (LanguageService.Create(marked.Remove(index, 1)), line, column);
    }

    [Fact]
    public void Signature_help_skips_the_piped_parameter()
    {
        var (service, line, column) = At(Helpers + "print(5 |> between(@");
        SignatureHelp? help = service.GetSignatureHelp(line, column);

        Assert.Equal("between(x, low, high)", help?.Signatures.Single().Label);
        Assert.Equal(1, help?.ActiveParameter);
    }

    [Fact]
    public void Signature_help_picks_the_overload_that_fits_with_the_piped_value()
    {
        var (service, line, column) = At("print(\"hello\" |> \"x\".substring(@");
        SignatureHelp? help = service.GetSignatureHelp(line, column);

        Assert.NotNull(help);
        Assert.Equal(1, help.ActiveParameter);
        Assert.Equal("substring(start, end)", help.Signatures[help.ActiveSignature].Label);
    }

    [Fact]
    public void Piped_results_keep_their_types_for_completion()
    {
        var (service, line, column) = At("let s = 1 |> str;\ns.@");
        CompletionResult result = service.GetCompletions(line, column);

        Assert.Contains("upper", result.Items.Select(i => i.Label));
    }
}
