using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using AvaloniaEdit.Highlighting;
using SmoltEditor.Editor;
using SmoltEditor.Theming;
using SmoltEditor.Views;

namespace SmoltEditor.Tests;

/// <summary>Colouring of Markdown and HTML files.</summary>
public sealed class MarkupHighlightingTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"smolt-markup-{Guid.NewGuid():N}");

    public MarkupHighlightingTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    /// <summary>The name of the innermost colour at the first character of a part of the text.</summary>
    private static string? ColourAt(IHighlightingDefinition definition, string text, string part, int occurrence = 0)
    {
        TextDocument document = new(text.Replace("\r\n", "\n"));
        int offset = -1;
        for (int i = 0; i <= occurrence; i++)
            offset = document.Text.IndexOf(part, offset + 1, StringComparison.Ordinal);
        Assert.True(offset >= 0, $"'{part}' not found");

        DocumentHighlighter highlighter = new(document, definition);
        DocumentLine line = document.GetLineByOffset(offset);
        HighlightedLine highlighted = highlighter.HighlightLine(line.LineNumber);
        return highlighted.Sections
            .Where(s => s.Offset <= offset && offset < s.Offset + s.Length)
            .OrderBy(s => s.Length)
            .FirstOrDefault()?.Color.Name;
    }

    private static string? Markdown(string text, string part, int occurrence = 0) =>
        ColourAt(ThemedHighlighting.Markdown.Definition, text, part, occurrence);

    private static string? Html(string text, string part, int occurrence = 0) =>
        ColourAt(ThemedHighlighting.Html.Definition, text, part, occurrence);

    [AvaloniaFact]
    public void Markdown_blocks_are_coloured()
    {
        const string text = """
            # Smolt
            Some text
            > A quote
            - an item
            1. a step
            ---
            ```js
            let x = "# not a heading"
            ```
            After
            """;

        Assert.Equal("Heading", Markdown(text, "# Smolt"));
        Assert.Null(Markdown(text, "Some text"));
        Assert.Equal("Quote", Markdown(text, "> A quote"));
        Assert.Equal("List", Markdown(text, "- an"));
        Assert.Equal("List", Markdown(text, "1."));
        Assert.Null(Markdown(text, "an item"));
        Assert.Equal("Rule", Markdown(text, "---"));
        Assert.Equal("Code", Markdown(text, "let x"));
        Assert.Equal("Code", Markdown(text, "# not"));
        Assert.Null(Markdown(text, "After"));
    }

    [AvaloniaFact]
    public void Markdown_inline_marks_are_coloured()
    {
        const string text = "Use **bold**, *italic*, `code`, [a link](https://example.com) and snake_case_names.";

        Assert.Equal("Bold", Markdown(text, "bold"));
        Assert.Equal("Italic", Markdown(text, "italic"));
        Assert.Equal("Code", Markdown(text, "code"));
        Assert.Equal("Link", Markdown(text, "a link"));
        Assert.Null(Markdown(text, "case"));
        Assert.Null(Markdown(text, "Use"));
    }

    [AvaloniaFact]
    public void Html_tags_attributes_and_entities_are_coloured()
    {
        const string text = """
            <!DOCTYPE html>
            <!-- a comment -->
            <p class="intro" hidden>Fish &amp; chips</p>
            """;

        Assert.Equal("Doctype", Html(text, "DOCTYPE"));
        Assert.Equal("Comment", Html(text, "a comment"));
        Assert.Equal("Tag", Html(text, "<p"));
        Assert.Equal("Attribute", Html(text, "class"));
        Assert.Equal("Value", Html(text, "intro"));
        Assert.Equal("Attribute", Html(text, "hidden"));
        Assert.Null(Html(text, "Fish"));
        Assert.Equal("Entity", Html(text, "&amp;"));
        Assert.Equal("Tag", Html(text, "</p>"));
    }

    [AvaloniaFact]
    public void Html_script_and_style_are_coloured_as_code()
    {
        const string text = """
            <script type="module">
              // count the fish
              const total = 3 + "4"
            </script>
            <style>
              .intro { color: #336699; margin: 2px }
            </style>
            <p>const</p>
            """;

        Assert.Equal("Attribute", Html(text, "type"));
        Assert.Equal("Comment", Html(text, "count the fish"));
        Assert.Equal("Keyword", Html(text, "const total"));
        Assert.Equal("Number", Html(text, "3 +"));
        Assert.Equal("Value", Html(text, "\"4\""));
        Assert.Equal("Tag", Html(text, "</script>"));
        Assert.Equal("Selector", Html(text, ".intro"));
        Assert.Equal("Property", Html(text, "color"));
        Assert.Equal("Number", Html(text, "#336699"));
        Assert.Equal("Tag", Html(text, "</style>"));
        Assert.Null(Html(text, "const", occurrence: 1));
    }

    [AvaloniaFact]
    public void Themes_without_markup_colours_fall_back_to_code_colours()
    {
        ThemePalette palette = new(new ThemeCatalog(null).Load("dark-plus"));
        HighlightRole heading = ThemedHighlighting.Markdown.Roles["Heading"];
        HighlightRole bold = ThemedHighlighting.Markdown.Roles["Bold"];

        TokenStyle headingStyle = ThemedHighlighting.Markdown.StyleOf(heading, palette);
        Assert.Equal(palette.Style("keyword.control").Foreground, headingStyle.Foreground);
        Assert.True(headingStyle.Bold);

        TokenStyle boldStyle = ThemedHighlighting.Markdown.StyleOf(bold, palette);
        Assert.Equal(palette.EditorText, boldStyle.Foreground);
        Assert.True(boldStyle.Bold);
    }

    [AvaloniaTheory]
    [InlineData("notes.md", "Markdown")]
    [InlineData("page.html", "HTML")]
    [InlineData("script.smolt", "Smolt")]
    [InlineData("data.csv", null)]
    public async Task Files_are_coloured_by_their_extension(string name, string? rules)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, "text");
        MainWindow window = new();
        window.Show();

        await window.ViewModel.OpenFileAsync(path);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(rules, window.Editor.SyntaxHighlighting?.Name);
    }

    [AvaloniaFact]
    public void Markdown_takes_its_colours_from_the_theme()
    {
        ThemePalette light = new(new ThemeCatalog(null).Load("smolt-light"));
        IHighlightingDefinition definition = ThemedHighlighting.Markdown.For(light);

        Color expected = ThemedHighlighting.Markdown.StyleOf(ThemedHighlighting.Markdown.Roles["Heading"], light).Foreground!.Value;
        Assert.Equal(expected, definition.GetNamedColor("Heading").Foreground.GetColor(null));
    }
}
