using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>
/// Editor support for the newer syntax: for-in loops, interpolation, defaults, destructuring,
/// try/catch and match.
/// </summary>
public class LanguageFeatureToolingTests
{
    private static (LanguageService Service, int Line, int Column) At(string marked)
    {
        marked = marked.Replace("\r\n", "\n");
        int index = marked.IndexOf('|');
        Assert.True(index >= 0, "missing | marker");
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        return (LanguageService.Create(marked.Remove(index, 1)), line, column);
    }

    private static string[] Labels(string marked)
    {
        var (service, line, column) = At(marked);
        return service.GetCompletions(line, column).Items.Select(i => i.Label).ToArray();
    }

    private static string? SignatureLabel(string marked)
    {
        var (service, line, column) = At(marked);
        return service.GetSignatureHelp(line, column)?.Signatures.Single().Label;
    }

    private static int RenameCount(string marked)
    {
        var (service, line, column) = At(marked);
        RenameResult result = service.Rename(line, column, "renamed");
        Assert.Null(result.Error);
        return result.Locations.Count;
    }

    [Theory]
    [InlineData("in")]
    [InlineData("try")]
    [InlineData("catch")]
    [InlineData("throw")]
    [InlineData("yield")]
    [InlineData("match")]
    public void New_keywords_are_completed_and_documented(string keyword)
    {
        Assert.Contains(keyword, Labels("|"));
        Assert.NotNull(KeywordDocs.For(keyword));
    }

    [Fact]
    public void Range_is_offered_as_a_built_in()
    {
        Assert.Contains("range", Labels("|"));
        var (service, line, column) = At("range(|");
        Assert.Equal(
            ["range(end)", "range(start, end)", "range(start, end, step)"],
            service.GetSignatureHelp(line, column)?.Signatures.Select(s => s.Label)
        );
    }

    [Fact]
    public void Completion_works_inside_an_interpolation()
    {
        Assert.Contains("count", Labels("let count = 1;\nprint(\"n: ${co|}\");"));
    }

    [Fact]
    public void Completion_inside_an_interpolation_with_braces_of_its_own()
    {
        Assert.Contains(
            "count",
            Labels("let count = 1;\nprint(\"n: ${[1].map((x) => { return x; }).len() + co|}\");")
        );
    }

    [Fact]
    public void Completion_stops_in_the_string_text_after_an_interpolation()
    {
        Assert.Empty(Labels("let count = 1;\nprint(\"${count} co|\");"));
    }

    [Fact]
    public void Hover_on_an_interpolated_variable_shows_its_declaration()
    {
        var (service, line, column) = At("let count = 1;\nprint(\"n: ${cou|nt}\");");

        Assert.Contains("let count", service.GetHover(line, column)?.Title);
    }

    [Fact]
    public void Signature_help_shows_default_values()
    {
        Assert.Equal(
            "greet(name, greeting = \"Hello\")",
            SignatureLabel("fun greet(name, greeting = \"Hello\") {}\ngreet(|")
        );
    }

    [Fact]
    public void Signature_help_for_a_lambda_shows_default_values()
    {
        Assert.Equal(
            "scale(x, by = 2)",
            SignatureLabel("let scale = (x, by = 2) => x * by;\nscale(|")
        );
    }

    [Fact]
    public void Loop_variable_is_completed_in_the_loop_body_only()
    {
        Assert.Contains("item", Labels("for (let item in [1, 2]) { print(it|); }"));
        Assert.DoesNotContain("item", Labels("for (let item in [1, 2]) { }\nprint(it|);"));
    }

    [Fact]
    public void Renaming_a_loop_variable_renames_its_uses()
    {
        Assert.Equal(3, RenameCount("for (let it|em in [1, 2]) { print(item); print(item); }"));
    }

    [Fact]
    public void Renaming_a_destructured_variable_renames_its_uses()
    {
        Assert.Equal(2, RenameCount("let [fir|st, second] = [1, 2];\nprint(first);"));
    }

    [Fact]
    public void Match_arm_bindings_are_completed_in_their_arm()
    {
        Assert.Contains(
            "radius",
            Labels(
                """
                match ([1, 2]) {
                  [radius, _] => print(ra|);
                }
                """
            )
        );
    }

    [Fact]
    public void Catch_variable_is_completed_in_the_catch_block()
    {
        Assert.Contains("problem", Labels("try { throw 1; } catch (problem) { print(pro|); }"));
    }

    [Fact]
    public void Outline_lists_destructured_globals()
    {
        IReadOnlyList<OutlineItem> outline = LanguageService
            .Create("let [width, height] = [3, 4];")
            .GetOutline();

        Assert.Equal(["width", "height"], outline.Select(i => i.Name));
        Assert.All(outline, i => Assert.Equal(OutlineKind.Variable, i.Kind));
    }

    [Theory]
    [InlineData("for (let x in")]
    [InlineData("for (let x in items")]
    [InlineData("for (let [a, b] in")]
    [InlineData("match (x) {")]
    [InlineData("match (x) { 1 =>")]
    [InlineData("match (x) { [a, b")]
    [InlineData("try {")]
    [InlineData("try { } catch (")]
    [InlineData("let x = a ? b")]
    [InlineData("print(\"total: ${")]
    [InlineData("print(\"total: ${a +")]
    [InlineData("fun f(a, b =")]
    [InlineData("let [a, b")]
    public void Half_typed_new_syntax_is_analysed_without_throwing(string source)
    {
        AnalysisResult analysis = SmoltLang.Analyze(source);

        Assert.NotEmpty(analysis.Diagnostics);
        Assert.NotNull(LanguageService.Create(source).GetOutline());
    }
}
