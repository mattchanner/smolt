using Avalonia.Headless.XUnit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Highlighting;
using SmoltEditor.Editor;

namespace SmoltEditor.Tests;

public class HighlightingTests
{
    /// <summary>The name of the innermost colour at each character of a one-line script.</summary>
    private static string?[] ColoursOf(string text)
    {
        TextDocument document = new(text);
        DocumentHighlighter highlighter = new(document, ThemedHighlighting.Smolt.Definition);
        HighlightedLine line = highlighter.HighlightLine(1);

        string?[] colours = new string?[text.Length];
        foreach (HighlightedSection section in line.Sections.OrderBy(s => s.Length).Reverse())
            for (int i = section.Offset; i < section.Offset + section.Length; i++)
                colours[i] = section.Color.Name;
        return colours;
    }

    private static string? ColourAt(string text, string part) =>
        ColoursOf(text)[text.IndexOf(part)];

    [AvaloniaTheory]
    [InlineData("in")]
    [InlineData("try")]
    [InlineData("catch")]
    [InlineData("throw")]
    [InlineData("yield")]
    [InlineData("match")]
    public void New_keywords_are_highlighted(string keyword)
    {
        Assert.Equal("Keyword", ColourAt($"{keyword} x", keyword));
    }

    [AvaloniaFact]
    public void Static_is_highlighted_as_a_declaration()
    {
        Assert.Equal("Declaration", ColourAt("static origin() {}", "static"));
    }

    [AvaloniaFact]
    public void Set_before_a_setter_name_is_highlighted_as_a_declaration()
    {
        Assert.Equal("Declaration", ColourAt("static set area(value) {}", "set"));
        Assert.Equal("Declaration", ColourAt("set area(value) {}", "set"));
        Assert.Null(ColourAt("store.set(key, value)", "set"));
        Assert.Null(ColourAt("set(key, value) {}", "set"));
        Assert.Equal("Builtin", ColourAt("let s = Set([1])", "Set"));
    }

    [AvaloniaFact]
    public void Enum_before_a_name_and_brace_is_highlighted_as_a_declaration()
    {
        Assert.Equal("Declaration", ColourAt("enum Status { Pending, Shipped }", "enum"));
        Assert.Equal("FunctionName", ColourAt("enum Status { Pending, Shipped }", "Status"));
        Assert.Equal("FunctionName", ColourAt("enum Status{}", "Status"));
        Assert.Null(ColourAt("let enum = 3", "enum"));
        Assert.Null(ColourAt("print(enum + 1)", "enum"));
    }

    [AvaloniaFact]
    public void Range_is_highlighted_as_a_built_in()
    {
        Assert.Equal("Builtin", ColourAt("range(3)", "range"));
    }

    [AvaloniaFact]
    public void Code_inside_an_interpolation_is_highlighted_as_code()
    {
        const string text = "print(\"total: ${count + 1} items\");";

        Assert.Equal("String", ColourAt(text, "total"));
        Assert.Equal("Interpolation", ColourAt(text, "${"));
        Assert.Equal("Code", ColourAt(text, "count"));
        Assert.Equal("Number", ColourAt(text, "1}"));
        Assert.Equal("String", ColourAt(text, "items"));
    }

    [AvaloniaFact]
    public void An_escaped_dollar_does_not_start_an_interpolation()
    {
        const string text = "print(\"\\${count}\");";

        Assert.Equal("String", ColourAt(text, "count"));
    }
}
