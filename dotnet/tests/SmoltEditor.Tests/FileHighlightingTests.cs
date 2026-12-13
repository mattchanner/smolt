using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using AvaloniaEdit.Highlighting;
using SmoltEditor.Editor;
using SmoltEditor.Theming;
using SmoltEditor.Views;

namespace SmoltEditor.Tests;

/// <summary>Colouring of files other than scripts: Markdown, HTML, JSON, CSV and XML.</summary>
public sealed class FileHighlightingTests : IDisposable
{
    private readonly string folder = Path.Combine(
        Path.GetTempPath(),
        $"smolt-markup-{Guid.NewGuid():N}"
    );

    public FileHighlightingTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    /// <summary>The name of the innermost colour at the first character of a part of the text.</summary>
    private static string? ColourAt(
        IHighlightingDefinition definition,
        string text,
        string part,
        int occurrence = 0
    )
    {
        TextDocument document = new(text.Replace("\r\n", "\n"));
        int offset = -1;
        for (int i = 0; i <= occurrence; i++)
            offset = document.Text.IndexOf(part, offset + 1, StringComparison.Ordinal);
        Assert.True(offset >= 0, $"'{part}' not found");

        DocumentHighlighter highlighter = new(document, definition);
        DocumentLine line = document.GetLineByOffset(offset);
        HighlightedLine highlighted = highlighter.HighlightLine(line.LineNumber);
        return highlighted
            .Sections.Where(s => s.Offset <= offset && offset < s.Offset + s.Length)
            .OrderBy(s => s.Length)
            .FirstOrDefault()
            ?.Color.Name;
    }

    private static string? Markdown(string text, string part, int occurrence = 0) =>
        ColourAt(ThemedHighlighting.Markdown.Definition, text, part, occurrence);

    private static string? Html(string text, string part, int occurrence = 0) =>
        ColourAt(ThemedHighlighting.Html.Definition, text, part, occurrence);

    private static string? Json(string text, string part, int occurrence = 0) =>
        ColourAt(ThemedHighlighting.Json.Definition, text, part, occurrence);

    private static string? Csv(string text, string part, int occurrence = 0) =>
        ColourAt(ThemedHighlighting.Csv.Definition, text, part, occurrence);

    private static string? Xml(string text, string part, int occurrence = 0) =>
        ColourAt(ThemedHighlighting.Xml.Definition, text, part, occurrence);

    private static string? Js(string text, string part, int occurrence = 0) =>
        ColourAt(ThemedHighlighting.JavaScript.Definition, text, part, occurrence);

    private static string? Css(string text, string part, int occurrence = 0) =>
        ColourAt(ThemedHighlighting.Css.Definition, text, part, occurrence);

    [AvaloniaFact]
    public void Javascript_is_coloured()
    {
        const string text = """
            // totals
            export async function total(items) {
              const sum = items.reduce((a, b) => a + b, 0x1F)
              if (sum > 1_000) return null
              return `total: ${sum.toFixed(2)} for ${this.name}`
            }
            """;

        Assert.Equal("Comment", Js(text, "totals"));
        Assert.Equal("Keyword", Js(text, "export"));
        Assert.Equal("Declaration", Js(text, "async"));
        Assert.Equal("Declaration", Js(text, "function"));
        Assert.Equal("Function", Js(text, "total("));
        Assert.Equal("Function", Js(text, "reduce"));
        Assert.Equal("Number", Js(text, "0x1F"));
        Assert.Equal("Number", Js(text, "1_000"));
        Assert.Equal("Literal", Js(text, "null"));
        Assert.Equal("String", Js(text, "total: "));
        Assert.Equal("Interpolation", Js(text, "${sum"));
        Assert.Equal("Code", Js(text, "sum.toFixed", 0));
        Assert.Equal("Number", Js(text, "2)"));
        Assert.Equal("This", Js(text, "this"));
        Assert.Equal("String", Js(text, " for "));
        Assert.Null(Js(text, "items)"));
    }

    private static string? Ts(string text, string part, int occurrence = 0) =>
        ColourAt(ThemedHighlighting.TypeScript.Definition, text, part, occurrence);

    [AvaloniaFact]
    public void Typescript_adds_its_own_words_to_javascript()
    {
        const string text = """
            // orders
            export interface Order { item: string; qty: number }
            type Id = string | null
            @Injectable()
            export abstract class Basket implements Iterable<Order> {
              private readonly orders: Order[] = []
              total(): number { return this.orders.reduce((a, o) => a + o.qty, 0) as number }
            }
            """;

        Assert.Equal("Comment", Ts(text, "orders"));
        Assert.Equal("Keyword", Ts(text, "export"));
        Assert.Equal("Declaration", Ts(text, "interface"));
        Assert.Equal("Type", Ts(text, "Order {"));
        Assert.Equal("Type", Ts(text, "string;"));
        Assert.Equal("Type", Ts(text, "number }"));
        Assert.Equal("Declaration", Ts(text, "type Id"));
        Assert.Equal("Literal", Ts(text, "null"));
        Assert.Equal("Declaration", Ts(text, "@Injectable"));
        Assert.Equal("Declaration", Ts(text, "abstract"));
        Assert.Equal("Declaration", Ts(text, "class"));
        Assert.Equal("Declaration", Ts(text, "implements"));
        Assert.Equal("Type", Ts(text, "Iterable"));
        Assert.Equal("Declaration", Ts(text, "private"));
        Assert.Equal("Declaration", Ts(text, "readonly"));
        Assert.Equal("Function", Ts(text, "reduce"));
        Assert.Equal("This", Ts(text, "this"));
        Assert.Equal("Keyword", Ts(text, "as number"));
        Assert.Null(Ts(text, "item"));
    }

    private static string? Cs(string text, string part, int occurrence = 0) =>
        ColourAt(ThemedHighlighting.CSharp.Definition, text, part, occurrence);

    private static string? Yaml(string text, string part, int occurrence = 0) =>
        ColourAt(ThemedHighlighting.Yaml.Definition, text, part, occurrence);

    [AvaloniaFact]
    public void Csharp_is_coloured()
    {
        const string text = """"
            #nullable enable
            namespace Shop;

            /// <summary>An order.</summary>
            public sealed record Order(string Item, int Qty, decimal Price)
            {
                public decimal Total => Qty * Price * 1.2m;

                public override string ToString() =>
                    $"{Item} x{Qty}: {Total:C} {{braces}}" + @"C:\path ""quoted""" + 'x';

                static List<Order> Cheap(IEnumerable<Order> orders) => orders.Where(o => o.Total < 5 && o != null).ToList();
            }
            """";

        Assert.Equal("Preprocessor", Cs(text, "nullable"));
        Assert.Equal("Declaration", Cs(text, "namespace"));
        Assert.Equal("Comment", Cs(text, "An order"));
        Assert.Equal("Declaration", Cs(text, "public"));
        Assert.Equal("Declaration", Cs(text, "record"));
        Assert.Equal("Function", Cs(text, "Order("));
        Assert.Equal("BuiltinType", Cs(text, "string Item"));
        Assert.Equal("BuiltinType", Cs(text, "decimal Price"));
        Assert.Equal("Number", Cs(text, "1.2m"));
        Assert.Equal("Declaration", Cs(text, "override"));
        Assert.Equal("Function", Cs(text, "ToString"));
        Assert.Equal("String", Cs(text, "x{Qty"));
        Assert.Equal("Interpolation", Cs(text, "{Item"));
        Assert.Equal("Type", Cs(text, "Item}")); // code inside {...}, not the string
        Assert.Equal("String", Cs(text, "{{braces"));
        Assert.Equal("String", Cs(text, "quoted"));
        Assert.Equal("String", Cs(text, "'x'"));
        Assert.Equal("Type", Cs(text, "List<"));
        Assert.Equal("Type", Cs(text, "IEnumerable"));
        Assert.Equal("Function", Cs(text, "Cheap"));
        Assert.Equal("Function", Cs(text, "Where"));
        Assert.Equal("Literal", Cs(text, "null)"));
        Assert.Null(Cs(text, "orders.Where"));
    }

    [AvaloniaFact]
    public void Csharp_raw_strings_span_lines()
    {
        const string text = "var json = \"\"\"\n  { \"name\": \"Ada\" }\n  \"\"\";\nint after = 1;";

        Assert.Equal("String", Cs(text, "name"));
        Assert.Equal("BuiltinType", Cs(text, "int"));
    }

    [AvaloniaFact]
    public void Yaml_is_coloured()
    {
        const string text = """
            # Build settings
            ---
            name: smolt build
            version: 1.2
            enabled: true
            tags: [fast, "safe", 'it''s']
            path: C:/tools#not-a-comment
            defaults: &base
              retries: 3
            jobs:
              - name: test   # run the tests
                <<: *base
                script: |
                  dotnet test
            empty: ~
            """;

        Assert.Equal("Comment", Yaml(text, "Build settings"));
        Assert.Equal("Punctuation", Yaml(text, "---"));
        Assert.Equal("Key", Yaml(text, "name"));
        Assert.Null(Yaml(text, "smolt build"));
        Assert.Equal("Number", Yaml(text, "1.2"));
        Assert.Equal("Literal", Yaml(text, "true"));
        Assert.Equal("String", Yaml(text, "\"safe\""));
        Assert.Equal("String", Yaml(text, "s'"));
        Assert.Null(Yaml(text, "not-a-comment"));
        Assert.Equal("Anchor", Yaml(text, "&base"));
        Assert.Equal("Number", Yaml(text, "3"));
        Assert.Equal("Punctuation", Yaml(text, "- name"));
        Assert.Equal("Key", Yaml(text, "name", occurrence: 1));
        Assert.Equal("Comment", Yaml(text, "run the tests"));
        Assert.Equal("Anchor", Yaml(text, "*base"));
        Assert.Equal("Punctuation", Yaml(text, "|"));
        Assert.Null(Yaml(text, "dotnet test"));
        Assert.Equal("Literal", Yaml(text, "~"));
    }

    [AvaloniaFact]
    public void Css_is_coloured()
    {
        const string text = """
            /* layout */
            @media (max-width: 600px) {
              .card > a:hover, #main {
                --gap: 8px;
                color: rgb(0 0 0 / 50%) !important;
                font-family: "Segoe UI", sans-serif;
              }
            }
            """;

        Assert.Equal("Comment", Css(text, "layout"));
        Assert.Equal("AtRule", Css(text, "@media"));
        Assert.Equal("Number", Css(text, "600px"));
        Assert.Equal("Selector", Css(text, ".card"));
        Assert.Equal("Pseudo", Css(text, ":hover"));
        Assert.Equal("Selector", Css(text, "#main"));
        Assert.Equal("Property", Css(text, "--gap"));
        Assert.Equal("Number", Css(text, "8px"));
        Assert.Equal("Property", Css(text, "color"));
        Assert.Equal("Function", Css(text, "rgb"));
        Assert.Equal("Number", Css(text, "50%"));
        Assert.Equal("Important", Css(text, "!important"));
        Assert.Equal("String", Css(text, "\"Segoe"));
        Assert.Null(Css(text, "sans-serif"));
    }

    [AvaloniaFact]
    public void Html_takes_its_script_colours_from_the_same_theme()
    {
        ThemePalette light = new(new ThemeCatalog(null).Load("light-plus"));
        IHighlightingDefinition html = ThemedHighlighting.Html.For(light);
        const string text = "<script>\nconst x = 1\n</script>";

        TextDocument document = new(text);
        HighlightedLine line = new DocumentHighlighter(document, html).HighlightLine(2);
        HighlightingColor declaration = line
            .Sections.First(s => s.Offset == text.IndexOf("const"))
            .Color;

        Assert.Equal(
            ThemedHighlighting
                .JavaScript.For(light)
                .GetNamedColor("Declaration")
                .Foreground.GetColor(null),
            declaration.Foreground.GetColor(null)
        );
    }

    [AvaloniaFact]
    public void Json_names_values_and_comments_are_coloured()
    {
        const string text = """
            {
              // a comment
              "name": "Ada \"the\" first",
              "skills": ["dns", 2, -3.5e2, true, null],
              "away": {}
            }
            """;

        Assert.Equal("Comment", Json(text, "a comment"));
        Assert.Equal("Property", Json(text, "\"name\""));
        Assert.Equal("String", Json(text, "Ada"));
        Assert.Equal("String", Json(text, "first"));
        Assert.Equal("Property", Json(text, "\"skills\""));
        Assert.Equal("String", Json(text, "\"dns\""));
        Assert.Equal("Number", Json(text, "2,"));
        Assert.Equal("Number", Json(text, "-3.5e2"));
        Assert.Equal("Literal", Json(text, "true"));
        Assert.Equal("Literal", Json(text, "null"));
        Assert.Null(Json(text, "{", occurrence: 1));
    }

    [AvaloniaFact]
    public void Csv_columns_take_turns_at_six_colours()
    {
        const string text = "a,b,c,d,e,f,g,h";

        string[] colours = new[] { "a", "b", "c", "d", "e", "f", "g", "h" }
            .Select(part => Csv(text, part) ?? "none")
            .ToArray();

        Assert.Equal(
            [
                "Column1",
                "Column2",
                "Column3",
                "Column4",
                "Column5",
                "Column6",
                "Column1",
                "Column2",
            ],
            colours
        );
        Assert.Equal("Separator", Csv(text, ","));
    }

    [AvaloniaFact]
    public void A_comma_inside_quotes_does_not_start_a_csv_column()
    {
        const string text = "2026-09-05,\"Patel, Nisha\",Gifts,,\"say \"\"hi\"\"\",25.00";

        Assert.Equal("Column1", Csv(text, "2026"));
        Assert.Equal("Column2", Csv(text, "\"Patel"));
        Assert.Equal("Column2", Csv(text, "Nisha"));
        Assert.Equal("Column3", Csv(text, "Gifts"));
        Assert.Equal("Column5", Csv(text, "\"say"));
        Assert.Equal("Column5", Csv(text, "hi"));
        Assert.Equal("Column6", Csv(text, "25.00"));
    }

    [AvaloniaFact]
    public void Xml_and_svg_are_coloured()
    {
        const string text = """
            <?xml version="1.0"?>
            <!-- the mark -->
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 128 128">
              <rect rx='28' fill="#121A24" />
              <text>Fish &amp; chips<![CDATA[ <raw> ]]></text>
            </svg>
            """;

        Assert.Equal("Declaration", Xml(text, "xml version"));
        Assert.Equal("Comment", Xml(text, "the mark"));
        Assert.Equal("Tag", Xml(text, "<svg"));
        Assert.Equal("Attribute", Xml(text, "xmlns"));
        Assert.Equal("Value", Xml(text, "http"));
        Assert.Equal("Attribute", Xml(text, "viewBox"));
        Assert.Equal("Value", Xml(text, "'28'"));
        Assert.Equal("Tag", Xml(text, "/>"));
        Assert.Null(Xml(text, "Fish"));
        Assert.Equal("Entity", Xml(text, "&amp;"));
        Assert.Equal("CData", Xml(text, "<raw>"));
        Assert.Equal("Tag", Xml(text, "</svg>"));
    }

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
        const string text =
            "Use **bold**, *italic*, `code`, [a link](https://example.com) and snake_case_names.";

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
        Assert.Equal("Declaration", Html(text, "const total"));
        Assert.Equal("Number", Html(text, "3 +"));
        Assert.Equal("String", Html(text, "\"4\""));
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
    [InlineData("app.js", "JavaScript")]
    [InlineData("site.css", "CSS")]
    [InlineData("Program.cs", "C#")]
    [InlineData("build.yml", "YAML")]
    [InlineData("app.ts", "TypeScript")]
    [InlineData("view.tsx", "TypeScript")]
    [InlineData("data.json", "JSON")]
    [InlineData("data.csv", "CSV")]
    [InlineData("logo.svg", "XML")]
    [InlineData("SmoltEditor.csproj", "XML")]
    [InlineData("notes.txt", null)]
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

        Color expected = ThemedHighlighting
            .Markdown.StyleOf(ThemedHighlighting.Markdown.Roles["Heading"], light)
            .Foreground!.Value;
        Assert.Equal(expected, definition.GetNamedColor("Heading").Foreground.GetColor(null));
    }
}
