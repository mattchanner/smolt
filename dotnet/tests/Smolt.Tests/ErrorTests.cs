namespace Smolt.Tests;

public class ErrorTests
{
    [Fact]
    public void Number_with_trailing_dot_at_end_of_input_does_not_crash()
    {
        RunResult result = SmoltRunner.RunOnce("let x = 1.");

        Assert.True(result.HasError);
    }

    [Fact]
    public void Non_ascii_digits_are_not_numbers()
    {
        RunResult result = SmoltRunner.RunOnce("print(٣);");

        Assert.True(result.HasError);
        Assert.Contains("Unexpected character", result.Errors);
    }

    [Fact]
    public void Parse_errors_report_the_offending_token()
    {
        RunResult result = SmoltRunner.RunOnce("let = 1;");

        Assert.Contains("[line 1] Error at '=': Expect variable name.", result.Errors);
    }

    [Fact]
    public void Parse_errors_at_end_of_input_say_so()
    {
        RunResult result = SmoltRunner.RunOnce("let x = 1 +");

        Assert.Contains("Error at end: Expect expression.", result.Errors);
    }

    [Fact]
    public void Parser_recovers_and_reports_multiple_errors()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let = 1;
            1 + ;
            print(2);
            """
        );

        Assert.Equal(2, result.Errors.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Empty(result.Output);
    }

    [Fact]
    public void Function_declaration_requires_a_name()
    {
        RunResult result = SmoltRunner.RunOnce("fun (a) { return a; }");

        Assert.True(result.HasError);
        Assert.Contains("Expect function name.", result.Errors);
    }

    [Fact]
    public void List_index_out_of_range_is_a_runtime_error()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let l = [1];
            l.at(5);
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("out of range", result.Errors);
        Assert.Contains("[line 2]", result.Errors);
    }

    [Fact]
    public void List_remove_out_of_range_is_a_runtime_error()
    {
        RunResult result = SmoltRunner.RunOnce("[].remove(0);");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("out of range", result.Errors);
    }

    [Fact]
    public void Native_function_exception_is_a_runtime_error()
    {
        RunResult result = SmoltRunner.RunOnce("print(Math.round(1.5, 99));");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("[line 1]", result.Errors);
    }

    [Fact]
    public void Unknown_native_function_is_a_runtime_error()
    {
        RunResult result = SmoltRunner.RunOnce("Math.nope(1);");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Math has no 'nope'.", result.Errors);
    }

    [Fact]
    public void Calling_a_non_callable_is_a_runtime_error()
    {
        RunResult result = SmoltRunner.RunOnce("let x = 1; x();");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Only functions and classes can be called, not a number.", result.Errors);
    }

    [Fact]
    public void Wrong_argument_count_is_a_runtime_error()
    {
        RunResult result = SmoltRunner.RunOnce("fun f(a) {} f(1, 2);");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Expected 1 argument but got 2.", result.Errors);
    }

    [Fact]
    public void Wrong_argument_count_says_arguments_when_more_than_one_is_expected()
    {
        RunResult result = SmoltRunner.RunOnce("fun f(a, b) {} f(1);");

        Assert.Contains("Expected 2 arguments but got 1.", result.Errors);
    }

    [Fact]
    public void A_module_without_properties_words_a_missing_member_as_others_do()
    {
        RunResult result = SmoltRunner.RunOnce("Bytes.nope([]);");

        Assert.Contains("Bytes has no 'nope'.", result.Errors);
    }

    [Fact]
    public void Calling_a_missing_map_method_says_neither_method_nor_key_exists()
    {
        RunResult result = SmoltRunner.RunOnce("let m = { a: 1 }; m.nope(1);");

        Assert.Contains("Map has no method 'nope', and the map has no key 'nope'.", result.Errors);
    }

    [Fact]
    public void Diagnostics_are_recorded_with_line_and_kind()
    {
        SmoltLang smolt = new(TextWriter.Null, TextWriter.Null);

        smolt.Run(
            """
            print(1);
            let x = ;
            """
        );

        Diagnostic diagnostic = Assert.Single(smolt.Diagnostics);
        Assert.Equal(DiagnosticKind.Syntax, diagnostic.Kind);
        Assert.Equal(2, diagnostic.Line);
    }

    [Fact]
    public void Runtime_errors_are_recorded_as_diagnostics()
    {
        SmoltLang smolt = new(TextWriter.Null, TextWriter.Null);

        smolt.Run("print(1);\nprint(undefinedName);");

        Diagnostic diagnostic = Assert.Single(smolt.Diagnostics);
        Assert.Equal(DiagnosticKind.Runtime, diagnostic.Kind);
        Assert.Equal(2, diagnostic.Line);
    }

    [Fact]
    public void Check_reports_static_errors_without_running()
    {
        StringWriter output = new();
        SmoltLang smolt = new(output, TextWriter.Null);

        IReadOnlyList<Diagnostic> diagnostics = smolt.Check("print(1);\nreturn 2;");

        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2, diagnostic.Line);
        Assert.Equal("", output.ToString());
    }

    [Fact]
    public void Output_goes_to_the_supplied_writer()
    {
        StringWriter output = new();
        StringWriter errors = new();
        SmoltLang smolt = new(output, errors);

        smolt.Run("print(1); print(nope);");

        Assert.Equal("1" + System.Environment.NewLine, output.ToString());
        Assert.Contains("Undefined variable 'nope'", errors.ToString());
    }

    [Fact]
    public void A_broken_statement_inside_a_function_keeps_the_function()
    {
        AnalysisResult result = SmoltLang.Analyze(
            """
            fun f(a) {
                let x = 1;
                Math.
            }
            print(f);
            """
        );

        Assert.Single(result.Diagnostics);
        Assert.Equal(2, result.Statements.Count);
        Ast.FunctionStmt function = Assert.IsType<Ast.FunctionStmt>(result.Statements[0]);

        // "Math." is kept as the statement "Math", so the name still resolves while typing.
        Assert.Equal(2, function.Body.Count);
    }

    [Fact]
    public void A_stray_closing_brace_at_top_level_is_reported_without_hanging()
    {
        RunResult result = SmoltRunner.RunOnce("} print(1);");

        Assert.True(result.HasError);
    }
}
