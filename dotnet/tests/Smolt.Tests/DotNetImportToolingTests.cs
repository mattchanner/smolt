using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Editor tooling for 'import dotnet': the namespace's types complete, hover and check as a host's types do.</summary>
public class DotNetImportToolingTests
{
    private const string Imports = """
        import dotnet "System.Text" as text
        import dotnet "System" as sys

        """;

    private static (LanguageService Service, int Line, int Column) At(string marked)
    {
        marked = Imports + marked;
        int index = marked.IndexOf('|');
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        string source = marked.Remove(index, 1);
        return (new LanguageService(source, SmoltLang.Analyze(source)), line, column);
    }

    private static LanguageService Service(string source)
    {
        source = Imports + source;
        return new LanguageService(source, SmoltLang.Analyze(source));
    }

    private static string[] Labels(string marked)
    {
        var (service, line, column) = At(marked);
        return service.GetCompletions(line, column).Items.Select(i => i.Label).ToArray();
    }

    private static string[] Problems(LanguageService service) =>
        service
            .Analysis.Diagnostics.Concat(service.GetNameDiagnostics())
            .Concat(service.GetImportDiagnostics())
            .Select(d => d.Message)
            .ToArray();

    [Fact]
    public void The_alias_completes_the_namespaces_types_but_not_generic_ones()
    {
        var (service, line, column) = At("text.|");
        IReadOnlyList<CompletionItem> items = service.GetCompletions(line, column).Items;

        CompletionItem builder = items.Single(i => i.Label == "StringBuilder");
        Assert.Equal(CompletionKind.Class, builder.Kind);
        Assert.Equal("The .NET class System.Text.StringBuilder.", builder.Documentation);
        Assert.Contains("Encoding", items.Select(i => i.Label));
        Assert.DoesNotContain(
            "List",
            Labels("import dotnet \"System.Collections.Generic\" as generic\ngeneric.|")
        );
    }

    [Fact]
    public void A_types_statics_and_its_instances_members_complete()
    {
        Assert.Contains("max", Labels("sys.Math.|"));
        Assert.Contains("Friday", Labels("sys.DayOfWeek.|"));
        Assert.Contains("append", Labels("let sb = text.StringBuilder()\nsb.|"));
        Assert.Contains("insert", Labels("let sb = text.StringBuilder()\nsb.append(\"x\").|"));
    }

    [Fact]
    public void Hover_on_a_type_shows_its_constructors()
    {
        var (service, line, column) = At("let sb = text.String|Builder()");
        HoverInfo? hover = service.GetHover(line, column);

        Assert.NotNull(hover);
        Assert.StartsWith("StringBuilder(", hover.Title);
        Assert.Contains("\n", hover.Title);
        Assert.Equal("The .NET class System.Text.StringBuilder.", hover.Documentation);
    }

    [Fact]
    public void Hover_on_a_type_without_constructors_says_what_it_is()
    {
        var (service, line, column) = At("sys.Day|OfWeek.Friday");
        Assert.Equal("enum DayOfWeek", service.GetHover(line, column)?.Title);
    }

    [Fact]
    public void Hover_on_the_dotnet_word_explains_it()
    {
        var (service, _, _) = At("|");
        Assert.Equal("import dotnet", service.GetHover(1, 9)?.Title);
    }

    [Fact]
    public void Signature_help_lists_the_constructors()
    {
        var (service, line, column) = At("text.StringBuilder(|)");
        SignatureHelp? help = service.GetSignatureHelp(line, column);

        Assert.NotNull(help);
        Assert.True(help.Signatures.Count > 1);
        Assert.All(help.Signatures, s => Assert.StartsWith("StringBuilder(", s.Label));
    }

    [Fact]
    public void A_script_using_a_namespace_has_no_problems()
    {
        Assert.Empty(
            Problems(
                Service(
                    """
                    let sb = text.StringBuilder()
                    fun size(b: text.StringBuilder, day: sys.DayOfWeek) { return b.length }
                    print(size(sb, sys.DayOfWeek.Monday))
                    print(sb is text.StringBuilder)
                    """
                )
            )
        );
    }

    [Fact]
    public void A_namespace_that_doesnt_exist_is_reported_on_the_import()
    {
        LanguageService service = Service(
            "import dotnet \"System.Nope\" as nope\nimport dotnet \"System.Text.StringBuilder\" as sb\n"
        );

        Assert.Equal(
            [
                "There's no .NET namespace 'System.Nope'.",
                "'System.Text.StringBuilder' is a .NET type, not a namespace: import \"System.Text\" and use its StringBuilder.",
            ],
            service.GetImportDiagnostics().Select(d => d.Message)
        );
        Assert.Equal(3, service.GetImportDiagnostics()[0].Line);
    }

    [Fact]
    public void A_hint_naming_a_type_checks_arguments_and_completes()
    {
        LanguageService service = Service(
            """
            fun size(b: text.StringBuilder) { return b.length }
            size("abc")
            size(text.StringBuilder())
            print(sys)
            """
        );

        Diagnostic warning = Assert.Single(service.GetNameDiagnostics());
        Assert.True(warning.IsWarning);
        Assert.Equal("size(b: text.StringBuilder) is given a string.", warning.Message);

        Assert.Contains("append", Labels("fun size(b: text.StringBuilder) { b.| }"));
    }

    [Fact]
    public void The_modules_panel_lists_the_namespaces_types()
    {
        ModuleItem import = Service("").GetModules().Single(m => m.Key == "import/text");

        Assert.Equal("System.Text", import.Detail);
        Assert.Equal(["import dotnet \"System.Text\" as text"], import.Signatures);
        ModuleItem builder = import.Children.Single(c => c.Name == "StringBuilder");
        Assert.Equal(ModuleItemKind.Class, builder.Kind);
        Assert.Equal(["text.StringBuilder"], builder.Signatures);
    }

    [Fact]
    public void The_alias_and_its_use_are_one_symbol_for_rename()
    {
        var (service, line, column) = At("print(te|xt.StringBuilder)");
        Assert.Equal(2, service.FindReferences(line, column).Count);
    }
}
