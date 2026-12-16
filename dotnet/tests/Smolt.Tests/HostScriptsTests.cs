using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Scripts a host gives by name (<see cref="SmoltLang.AddScript"/>), which imports find before the disk.</summary>
public class HostScriptsTests
{
    private const string Tax = """
        let rate = 0.2
        fun add(amount) {
            return amount * (1 + rate)
        }
        let _hidden = 1
        """;

    private static (SmoltLang Smolt, StringWriter Output, StringWriter Errors) Make()
    {
        StringWriter output = new();
        StringWriter errors = new();
        SmoltLang smolt = new(output, errors);
        smolt.AddScript("common/tax", Tax);
        return (smolt, output, errors);
    }

    [Fact]
    public void An_import_finds_a_script_the_host_gave_by_name()
    {
        (SmoltLang smolt, StringWriter output, StringWriter errors) = Make();

        smolt.Run("import \"common/tax\" as tax\nprint(tax.add(100))");

        Assert.False(smolt.HasError, errors.ToString());
        Assert.Equal("120", output.ToString().Trim());
    }

    [Fact]
    public void The_name_may_be_written_with_its_extension()
    {
        (SmoltLang smolt, StringWriter output, _) = Make();

        smolt.Run("import \"common/tax.smolt\" as tax\nprint(tax.rate)");

        Assert.Equal("0.2", output.ToString().Trim());
    }

    [Fact]
    public void A_hosts_script_is_found_outside_the_folder_imports_are_confined_to()
    {
        (SmoltLang smolt, StringWriter output, StringWriter errors) = Make();
        smolt.Imports = ImportPolicy.Scripts;
        smolt.Locator = ModuleLocator.Within(AppContext.BaseDirectory);

        smolt.Run("import \"common/tax\" as tax\nprint(tax.rate)");

        Assert.False(smolt.HasError, errors.ToString());
        Assert.Equal("0.2", output.ToString().Trim());
    }

    [Fact]
    public void A_hosts_script_can_import_another()
    {
        (SmoltLang smolt, StringWriter output, StringWriter errors) = Make();
        smolt.AddScript(
            "pricing",
            "import \"common/tax\" as tax\nfun price(n) {\n    return tax.add(n)\n}"
        );

        smolt.Run("import \"pricing\" as pricing\nprint(pricing.price(10))");

        Assert.False(smolt.HasError, errors.ToString());
        Assert.Equal("12", output.ToString().Trim());
    }

    [Fact]
    public void Adding_a_name_again_replaces_the_script_for_the_next_run()
    {
        (SmoltLang smolt, StringWriter output, _) = Make();
        smolt.AddScript("common/tax", "let rate = 0.1");

        smolt.Run("import \"common/tax\" as tax\nprint(tax.rate)");

        Assert.Equal("0.1", output.ToString().Trim());
    }

    [Fact]
    public void An_error_in_a_hosts_script_names_it()
    {
        (SmoltLang smolt, _, StringWriter errors) = Make();
        smolt.AddScript("broken", "fun f() {\n    return nope\n}");

        smolt.Run("import \"broken\" as b\nb.f()");

        Assert.Contains("[broken.smolt line 2]", errors.ToString());
    }

    [Fact]
    public void No_imports_refuses_a_hosts_script_too()
    {
        (SmoltLang smolt, _, StringWriter errors) = Make();
        smolt.Imports = ImportPolicy.None;

        smolt.Run("import \"common/tax\" as tax");

        Assert.True(smolt.HasRuntimeError);
    }

    [Fact]
    public void Tooling_completes_a_hosts_scripts_members_and_reports_no_problem()
    {
        (SmoltLang smolt, _, _) = Make();
        string source = "import \"common/tax\" as tax\ntax.";

        LanguageService service = smolt.LanguageServiceFor(source);

        Assert.Empty(service.GetImportDiagnostics());
        IEnumerable<string> labels = service.GetCompletions(2, 5).Items.Select(i => i.Label);
        Assert.Contains("add", labels);
        Assert.Contains("rate", labels);
        Assert.DoesNotContain("_hidden", labels);
    }

    [Fact]
    public void Tooling_reports_a_name_the_host_didnt_give()
    {
        (SmoltLang smolt, _, _) = Make();
        string path = Path.Combine(AppContext.BaseDirectory, "main.smolt");

        LanguageService service = smolt.LanguageServiceFor("import \"common/vat\" as vat", path);

        Assert.Contains(service.GetImportDiagnostics(), d => d.Message.Contains("common/vat"));
    }
}
