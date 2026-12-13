using Smolt.Modules;
using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Editor tooling for a host's scripts knows the globals and modules the host gives them.</summary>
public class HostToolingTests
{
    [SmoltModule("Tax")]
    public static class TaxModule
    {
        [Doc("Adds tax to an amount.")]
        public static double Add(double amount) => amount * 1.2;
    }

    private static SmoltLang Host()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.AddModule(typeof(TaxModule));
        smolt.SetGlobal("discount", (double total) => total * 0.9, "Takes 10% off a total.");
        smolt.SetGlobal("customer", "Ada");
        return smolt;
    }

    private static (LanguageService Service, int Line, int Column) At(
        SmoltLang smolt,
        string marked
    )
    {
        int index = marked.IndexOf('|');
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        return (smolt.LanguageServiceFor(marked.Remove(index, 1)), line, column);
    }

    [Fact]
    public void Completion_offers_the_hosts_globals_and_modules()
    {
        var (service, line, column) = At(Host(), "|");

        string[] labels = service.GetCompletions(line, column).Items.Select(i => i.Label).ToArray();

        Assert.Contains("Tax", labels);
        Assert.Contains("discount", labels);
        Assert.Contains("customer", labels);
        Assert.Contains("Math", labels);
    }

    [Fact]
    public void Completion_offers_a_host_modules_functions()
    {
        var (service, line, column) = At(Host(), "Tax.|");

        Assert.Contains("add", service.GetCompletions(line, column).Items.Select(i => i.Label));
    }

    [Fact]
    public void Hover_shows_a_host_functions_documentation()
    {
        var (service, line, column) = At(Host(), "print(disc|ount(10))");

        Assert.Equal("Takes 10% off a total.", service.GetHover(line, column)?.Documentation);
    }

    [Fact]
    public void Signature_help_covers_a_host_module_function()
    {
        var (service, line, column) = At(Host(), "Tax.add(|");

        SignatureHelp? help = service.GetSignatureHelp(line, column);

        Assert.NotNull(help);
        Assert.Contains("amount", help.Signatures[0].Label);
    }

    [Fact]
    public void The_hosts_names_are_not_reported_as_undeclared()
    {
        LanguageService service = Host()
            .LanguageServiceFor("print(discount(Tax.add(10)))\nprint(customer)\nprint(nope)");

        Assert.Equal(
            ["'nope' isn't declared anywhere."],
            service.GetNameDiagnostics().Select(d => d.Message)
        );
    }

    [Fact]
    public void Built_ins_the_host_left_out_are_not_offered_and_are_reported()
    {
        SmoltLang smolt = Host();
        smolt.UseBuiltins(Builtins.Safe);
        LanguageService service = smolt.LanguageServiceFor("print(File)");

        Assert.DoesNotContain("File", service.GetCompletions(1, 1).Items.Select(i => i.Label));
        Assert.Equal(
            ["'File' isn't available to this script."],
            service.GetNameDiagnostics().Select(d => d.Message)
        );
    }

    [Fact]
    public void The_modules_panel_lists_the_hosts_modules()
    {
        IEnumerable<string> builtins = Host()
            .LanguageServiceFor("")
            .GetModules()
            .Single(m => m.Key == "builtin")
            .Children.Select(c => c.Name);

        Assert.Contains("Tax", builtins);
        Assert.Contains("discount", builtins);
    }

    [Fact]
    public void Tooling_made_without_a_host_sees_only_the_standard_built_ins()
    {
        LanguageService service = LanguageService.Create("print(discount(1))");

        Assert.Same(Builtins.All, service.Natives);
        Assert.Equal(
            ["'discount' isn't declared anywhere."],
            service.GetNameDiagnostics().Select(d => d.Message)
        );
    }
}
