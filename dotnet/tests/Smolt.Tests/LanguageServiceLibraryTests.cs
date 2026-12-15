using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>The editor's view of the standard library: completion, hover and signature help.</summary>
public class LanguageServiceLibraryTests
{
    private static (LanguageService Service, int Line, int Column) At(string marked)
    {
        marked = marked.Replace("\r\n", "\n");
        int index = marked.IndexOf('|');
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        return (LanguageService.Create(marked.Remove(index, 1)), line, column);
    }

    private static string[] Members(string marked)
    {
        var (service, line, column) = At(marked);
        CompletionResult result = service.GetCompletions(line, column);
        Assert.True(result.IsMemberCompletion);
        return result.Items.Select(i => i.Label).ToArray();
    }

    private static string[] NamesOf(NativeType type) =>
        type
            .Methods.Select(m => m.Name)
            .Concat(type.Properties.Select(p => p.Name))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    [Theory]
    [InlineData("let n = 5;\nn.|")]
    [InlineData("let n = \"abc\".length;\nn.|")]
    [InlineData("let n = 2 * 3;\nn.|")]
    public void Number_values_offer_number_methods(string marked)
    {
        Assert.Equal(NamesOf(Library.Number), Members(marked));
    }

    [Theory]
    [InlineData("let s = \"abc\";\ns.|")]
    [InlineData("\"abc\".|")]
    [InlineData("let s = \"a\" + 1;\ns.|")]
    [InlineData("let s = str(1);\ns.|")]
    [InlineData("let s = input();\ns.|")]
    [InlineData("let s = \"abc\".upper();\ns.|")]
    [InlineData("let s = [\"a\"].join();\ns.|")]
    [InlineData("let s = \"abc\";\ns[0].|")]
    public void String_values_offer_string_methods(string marked)
    {
        Assert.Equal(NamesOf(Library.String), Members(marked));
    }

    [Theory]
    [InlineData("let parts = \"a,b\".split(\",\");\nparts.|")]
    [InlineData("let sorted = [3, 1].sort();\nsorted.|")]
    [InlineData("let doubled = [1].map((x) => x * 2);\ndoubled.|")]
    [InlineData("Map().keys().|")]
    public void List_results_offer_list_methods(string marked)
    {
        Assert.Equal(NamesOf(Library.List), Members(marked));
    }

    [Theory]
    [InlineData("let s = Set();\ns.|")]
    [InlineData("let s = Set([1]).union(Set([2]));\ns.|")]
    [InlineData("let s = Set([1]) + Set([2]);\ns.|")]
    public void Sets_offer_set_methods(string marked)
    {
        Assert.Equal(NamesOf(Library.Set), Members(marked));
    }

    [Fact]
    public void Maps_offer_map_methods()
    {
        Assert.Equal(NamesOf(Library.Map), Members("let m = Map();\nm.|"));
    }

    [Theory]
    [InlineData("Random.|", "Random")]
    [InlineData("File.|", "File")]
    public void Modules_offer_their_functions(string marked, string module)
    {
        Assert.Equal(NamesOf(Builtins.Find(module)!.Module!), Members(marked));
    }

    [Fact]
    public void Global_functions_are_offered_with_the_other_built_ins()
    {
        var (service, line, column) = At("let x = |");
        string[] labels = service.GetCompletions(line, column).Items.Select(i => i.Label).ToArray();

        Assert.Subset(
            new HashSet<string>(labels),
            new HashSet<string> { "str", "num", "type", "input", "Set", "Map", "Random", "File" }
        );
    }

    [Fact]
    public void Hover_on_a_string_method_shows_its_signatures_and_documentation()
    {
        var (service, line, column) = At("let s = \"abc\";\nprint(s.subs|tring(1));");
        HoverInfo? hover = service.GetHover(line, column);

        Assert.Equal("substring(start)\nsubstring(start, end)", hover?.Title);
        Assert.Contains("not including", hover?.Documentation);
    }

    [Fact]
    public void Hover_on_a_global_function()
    {
        var (service, line, column) = At("let name = inp|ut(\"Name? \");");
        HoverInfo? hover = service.GetHover(line, column);

        Assert.Equal("input()\ninput(prompt)", hover?.Title);
    }

    [Theory]
    [InlineData("let s = \"abc\";\nprint(|s);", "let s: string")]
    [InlineData("let s = Set();\nprint(|s);", "let s: set")]
    [InlineData("let m = Map();\nprint(|m);", "let m: map")]
    public void Hover_on_a_variable_names_its_library_type(string marked, string title)
    {
        var (service, line, column) = At(marked);

        Assert.Equal(title, service.GetHover(line, column)?.Title);
    }

    [Fact]
    public void Signature_help_lists_each_overload_of_a_method()
    {
        var (service, line, column) = At("let s = \"abc\";\ns.substring(1, |");
        SignatureHelp? help = service.GetSignatureHelp(line, column);

        Assert.NotNull(help);
        Assert.Equal(
            ["substring(start)", "substring(start, end)"],
            help.Signatures.Select(s => s.Label)
        );
        Assert.Equal(1, help.ActiveSignature);
        Assert.Equal(1, help.ActiveParameter);
    }

    [Fact]
    public void Signature_help_for_a_module_function()
    {
        var (service, line, column) = At("Random.between(1, |");
        SignatureHelp? help = service.GetSignatureHelp(line, column);

        Assert.Equal("between(min, max)", help?.Signatures.Single().Label);
    }

    [Fact]
    public void Signature_help_for_a_global_function()
    {
        var (service, line, column) = At("let n = num(|");

        Assert.Equal(
            ["num(value)", "num(text, base)"],
            service.GetSignatureHelp(line, column)?.Signatures.Select(s => s.Label)
        );
    }

    [Fact]
    public void Member_completion_inside_a_string_with_an_escaped_quote_offers_nothing()
    {
        var (service, line, column) = At("print(\"a \\\" b.|");
        CompletionResult result = service.GetCompletions(line, column);

        Assert.Empty(result.Items);
    }
}
