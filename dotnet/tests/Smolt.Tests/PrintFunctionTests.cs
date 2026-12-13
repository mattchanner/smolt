using Smolt.Parser;
using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>print as a built-in function, and the old "print x" statement it replaces.</summary>
public class PrintFunctionTests
{
    private static string Printed(string source)
    {
        StringWriter output = new(),
            errors = new();
        SmoltLang smolt = new(output, errors, TextReader.Null);
        smolt.Run(source);
        Assert.False(smolt.HasError || smolt.HasRuntimeError, errors.ToString());
        return output.ToString().Replace("\r\n", "\n");
    }

    // ---- The function ----

    [Fact]
    public void Prints_its_values_separated_by_spaces_then_a_new_line()
    {
        Assert.Equal(
            "1 two [3, \"four\"] nil true\n",
            Printed("print(1, \"two\", [3, \"four\"], nil, true)")
        );
    }

    [Fact]
    public void With_no_values_prints_an_empty_line()
    {
        Assert.Equal("a\n\nb\n", Printed("print(\"a\")\nprint()\nprint(\"b\")"));
    }

    [Fact]
    public void Returns_nil()
    {
        Assert.Equal("x\nnil\n", Printed("let result = print(\"x\")\nprint(result)"));
    }

    [Fact]
    public void Works_in_an_arrow_lambda_passed_along_and_piped_into()
    {
        Assert.Equal(
            "1\n2\n3\n4\n6\n",
            Printed(
                """
                [1, 2].forEach((x) => print(x))
                [3, 4].forEach(print)
                2 * 3 |> print
                """
            )
        );
    }

    [Fact]
    public void A_maps_forEach_gives_it_the_key_and_value()
    {
        Assert.Equal("a 1\n", Printed("let m = { a: 1 }\nm.forEach(print)"));
    }

    [Fact]
    public void Spreads_a_list_into_its_values()
    {
        Assert.Equal("1 2 3\n", Printed("print(...[1, 2, 3])"));
    }

    [Fact]
    public void Is_an_ordinary_name_a_script_can_shadow()
    {
        Assert.Equal(
            "shout: hi\n",
            Printed(
                """
                let say = print
                fun print(text) { say("shout: " + text) }
                print("hi")
                """
            )
        );
    }

    [Fact]
    public void Writing_too_much_is_reported_at_the_call()
    {
        StringWriter output = new(),
            errors = new();
        SmoltLang smolt = new(output, errors, TextReader.Null) { MaxOutput = 5 };

        smolt.Run("let a = 1\nprint(\"0123456789\")");

        Diagnostic error = Assert.Single(smolt.Diagnostics);
        Assert.Equal("The script wrote more than 5 characters.", error.Message);
        Assert.Equal(2, error.Line);
    }

    [Fact]
    public void Is_a_safe_built_in_and_can_be_withheld()
    {
        Assert.Contains("print", Builtins.Safe);

        StringWriter output = new(),
            errors = new();
        SmoltLang smolt = new(output, errors, TextReader.Null);
        smolt.UseBuiltins(["str"]);
        smolt.Run("print(1)");

        Assert.Equal("'print' isn't available to this script.", smolt.Diagnostics.Single().Message);
    }

    [Fact]
    public void Has_help_and_a_signature()
    {
        Assert.Contains("print(...values)", Printed("help(print)"));

        LanguageService service = LanguageService.Create("print(1, ");
        SignatureHelp? help = service.GetSignatureHelp(1, 10);
        Assert.Equal("print(...values)", help?.Signatures.Single().Label);
        Assert.Equal(0, help?.ActiveParameter);
    }

    [Fact]
    public void Is_no_longer_a_keyword()
    {
        Assert.Null(KeywordDocs.For("print"));
        Assert.Equal(
            TokenType.IDENTIFIER,
            new Scanner("print", new SmoltLang.DiagnosticCollector()).ScanTokens()[0].Type
        );
    }

    // ---- The old statement ----

    [Theory]
    [InlineData("print 1 + 2")]
    [InlineData("print \"a ${1} b\"")]
    [InlineData("print [1, 2]")]
    [InlineData("print -1")]
    [InlineData("print !true")]
    [InlineData("print nil")]
    [InlineData("print (1 + 2) * 3")]
    [InlineData("print (2).fixed(1)")]
    [InlineData("let x = 1; print ++x")]
    [InlineData("if (true) print \"yes\"; else print \"no\"")]
    public void The_old_statement_is_an_error_and_nothing_runs(string source)
    {
        StringWriter output = new(),
            errors = new();
        SmoltLang smolt = new(output, errors, TextReader.Null);

        smolt.Run(source);

        Assert.Equal("", output.ToString());
        Assert.True(smolt.HasError);
        Diagnostic error = smolt.Diagnostics.First();
        Assert.False(error.IsWarning);
        Assert.Equal(DiagnosticKind.Syntax, error.Kind);
        Assert.Equal(OldFormPrint.Message, error.Message);
        Assert.StartsWith("[line 1] Error at 'print': ", errors.ToString());
    }

    [Fact]
    public void Every_old_statement_is_reported_and_the_rest_still_parses()
    {
        AnalysisResult analysis = SmoltLang.Analyze("print 1\nlet x = 2\nprint x\nprint(x)");

        Assert.Equal([1, 3], analysis.Diagnostics.Select(d => d.Line));
        Assert.Equal(2, analysis.OldFormPrints.Count);
    }

    [Theory]
    [InlineData("print(1)")]
    [InlineData("print (1)")]
    [InlineData("print(1); print(2)")]
    [InlineData("print")]
    [InlineData("print;")]
    [InlineData("let p = print")]
    [InlineData("print = 1")]
    [InlineData("print\n1")]
    [InlineData("if (true) print(1); else print(2)")]
    public void Calls_and_uses_of_the_name_are_not_the_old_statement(string source)
    {
        AnalysisResult analysis = SmoltLang.Analyze(source);

        Assert.Empty(analysis.Diagnostics);
        Assert.Empty(analysis.OldFormPrints);
    }

    [Fact]
    public void A_compiled_script_with_the_old_statement_has_errors()
    {
        SmoltScript script = SmoltLang.Compile("print 1");

        Assert.True(script.HasErrors);
        Assert.Equal(OldFormPrint.Message, Assert.Single(script.Diagnostics).Message);
    }

    [Fact]
    public void An_imported_file_with_the_old_statement_doesnt_import()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "lib.smolt"), "print \"loaded\"\nlet n = 1");
            StringWriter output = new(),
                errors = new();
            SmoltLang smolt = new(output, errors, TextReader.Null)
            {
                BaseDirectory = folder,
                Locator = new ModuleLocator(null, []),
            };

            smolt.Run("import \"lib.smolt\" as lib\nprint(lib.n)");

            Assert.Equal("", output.ToString());
            Assert.True(smolt.HasRuntimeError);
            Assert.Contains(OldFormPrint.Message, errors.ToString());
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
