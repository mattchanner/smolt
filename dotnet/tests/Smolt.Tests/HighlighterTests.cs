using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>The highlighter colours source from its tokens, for the REPL and error excerpts.</summary>
public class HighlighterTests
{
    private static List<(string Text, HighlightKind Kind)> Pieces(string source) =>
        Highlighter
            .Highlight(source)
            .Select(s => (source.Substring(s.Start, s.Length), s.Kind))
            .ToList();

    [Fact]
    public void Keywords_literals_calls_and_types_are_told_apart()
    {
        var pieces = Pieces("let p = Point(1.5, \"a\") // note\nif (true) print(nil)");

        Assert.Contains(("let", HighlightKind.Keyword), pieces);
        Assert.Contains(("Point", HighlightKind.Type), pieces);
        Assert.Contains(("1.5", HighlightKind.Number), pieces);
        Assert.Contains(("\"a\"", HighlightKind.String), pieces);
        Assert.Contains(("// note", HighlightKind.Comment), pieces);
        Assert.Contains(("if", HighlightKind.Keyword), pieces);
        Assert.Contains(("true", HighlightKind.Constant), pieces);
        Assert.Contains(("print", HighlightKind.Function), pieces);
        Assert.Contains(("nil", HighlightKind.Constant), pieces);
        Assert.Contains(("=", HighlightKind.Operator), pieces);
        Assert.DoesNotContain(pieces, p => p.Text == "p");
    }

    [Fact]
    public void An_interpolation_keeps_its_code_coloured_as_code()
    {
        var pieces = Pieces("\"n=${n + 1}!\"");

        Assert.Equal(
            [
                ("\"n=", HighlightKind.String),
                ("${", HighlightKind.Interpolation),
                ("+", HighlightKind.Operator),
                ("1", HighlightKind.Number),
                ("}", HighlightKind.Interpolation),
                ("!\"", HighlightKind.String),
            ],
            pieces
        );
    }

    [Theory]
    [InlineData("let s = \"still typing", "\"still typing", HighlightKind.String)]
    [InlineData("1 /* open\ncomment", "/* open\ncomment", HighlightKind.Comment)]
    public void What_is_left_open_runs_to_the_end(string source, string rest, HighlightKind kind)
    {
        Assert.Equal((rest, kind), Pieces(source)[^1]);
    }

    [Theory]
    [InlineData("enum Status { A }", "enum")]
    [InlineData("data class Line(qty) {}", "data")]
    [InlineData("import \"x.smolt\" as x", "as")]
    [InlineData("import dotnet \"System\" as sys", "dotnet")]
    [InlineData("using (let f = open()) {}", "using")]
    public void Contextual_keywords_are_keywords_where_used_as_such(string source, string word)
    {
        Assert.Contains((word, HighlightKind.Keyword), Pieces(source));
    }

    [Fact]
    public void Contextual_keywords_are_names_elsewhere()
    {
        Assert.DoesNotContain(Pieces("let data = enum + as"), p =>
            p.Kind == HighlightKind.Keyword && p.Text != "let"
        );
    }

    [Fact]
    public void A_declared_function_is_coloured_as_one()
    {
        Assert.Contains(("area", HighlightKind.Function), Pieces("fun area { }"));
    }
}
