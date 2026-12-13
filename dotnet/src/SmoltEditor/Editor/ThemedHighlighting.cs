using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml;
using System.Xml.Linq;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;
using SmoltEditor.Theming;

namespace SmoltEditor.Editor;

/// <summary>
/// What one of a highlighting file's colours stands for. The theme colours it by the first of
/// its TextMate scopes that the theme has a colour for; with none, it is plain text.
/// </summary>
/// <param name="Plain">Always the editor's plain text colour, whatever the theme says.</param>
/// <param name="Bold">Bold whatever the theme says, as a Markdown heading or **strong** text is.</param>
public sealed record HighlightRole(
    string Name,
    string[] Scopes,
    bool Plain = false,
    bool Bold = false,
    bool Italic = false
);

/// <summary>
/// Rules for highlighting one kind of file (an .xshd file in Assets), coloured by a theme.
/// Smolt scripts, Markdown, HTML, JavaScript, TypeScript, CSS, C#, JSON, YAML, CSV and XML have
/// rules; other files are shown as plain text.
/// </summary>
public sealed class ThemedHighlighting
{
    public static readonly ThemedHighlighting Smolt = new(
        "Smolt.xshd",
        [
            new("Comment", ["comment.line.double-slash.smolt"]),
            new("String", ["string.quoted.double.smolt"]),
            new("Number", ["constant.numeric.smolt"]),
            new("Keyword", ["keyword.control.smolt"]),
            new("Declaration", ["storage.type.smolt"]),
            new("Literal", ["constant.language.smolt"]),
            new("SelfBase", ["variable.language.smolt"]),
            new("FunctionName", ["entity.name.function.smolt"]),
            new("Builtin", ["support.function.smolt"]),
            new("Interpolation", ["punctuation.definition.template-expression.smolt"]),
            // Code inside ${...}: drawn as plain code rather than in the string's colour.
            new("Code", ["source.smolt"], Plain: true),
        ]
    );

    // Themes made only for code often have no colours for markup, so most roles fall back to
    // a code scope that every theme colours: a heading to a keyword, a quote to a comment.

    public static readonly ThemedHighlighting Markdown = new(
        "Markdown.xshd",
        [
            new("Heading", ["markup.heading.markdown", "keyword.control"], Bold: true),
            new("Bold", ["markup.bold.markdown"], Bold: true),
            new("Italic", ["markup.italic.markdown"], Italic: true),
            new(
                "Code",
                [
                    "markup.inline.raw.string.markdown",
                    "markup.fenced_code.block.markdown",
                    "string.quoted",
                ]
            ),
            new("Quote", ["markup.quote.markdown", "comment.block"]),
            new("List", ["punctuation.definition.list.begin.markdown", "constant.numeric"]),
            new("Link", ["markup.underline.link.markdown", "support.function"]),
            new("Rule", ["meta.separator.markdown", "comment.block"]),
            new("Tag", ["entity.name.tag.html", "storage.type"]),
            new("Comment", ["comment.block.html"]),
        ]
    );

    public static readonly ThemedHighlighting Html = new(
        "Html.xshd",
        [
            new("Comment", ["comment.block.html"]),
            new("Tag", ["entity.name.tag.html", "storage.type"]),
            new(
                "Attribute",
                ["entity.other.attribute-name.html", "variable.parameter", "support.function"]
            ),
            new("Value", ["string.quoted.double.html"]),
            new("Entity", ["constant.character.entity.html", "constant.language"]),
            new("Doctype", ["meta.tag.metadata.doctype.html", "comment.block"]),
        ]
    );

    public static readonly ThemedHighlighting JavaScript = new(
        "JavaScript.xshd",
        [
            new("Comment", ["comment.line.double-slash.js"]),
            new("String", ["string.quoted.double.js"]),
            new("Number", ["constant.numeric.decimal.js"]),
            new("Keyword", ["keyword.control.flow.js"]),
            new("Declaration", ["storage.type.js"]),
            new("Literal", ["constant.language.js"]),
            new("This", ["variable.language.this.js"]),
            new("Function", ["entity.name.function.js"]),
            new("Interpolation", ["punctuation.definition.template-expression.begin.js"]),
            new("Code", ["source.js"], Plain: true),
        ]
    );

    // TypeScript's own words on top of the JavaScript rules, which it imports.
    public static readonly ThemedHighlighting TypeScript = new(
        "TypeScript.xshd",
        [
            new("Keyword", ["keyword.control.ts"]),
            new("Declaration", ["storage.type.ts"]),
            new("Type", ["entity.name.type.ts", "support.class"]),
        ]
    );

    public static readonly ThemedHighlighting CSharp = new(
        "CSharp.xshd",
        [
            new("Comment", ["comment.line.double-slash.cs"]),
            new("String", ["string.quoted.double.cs"]),
            new("Number", ["constant.numeric.cs"]),
            new("Keyword", ["keyword.control.cs"]),
            new("Declaration", ["storage.modifier.cs", "storage.type"]),
            new("BuiltinType", ["keyword.type.cs", "storage.type"]),
            new("Type", ["entity.name.type.cs", "support.class"]),
            new("Function", ["entity.name.function.cs"]),
            new("Literal", ["constant.language.cs"]),
            new("This", ["variable.language.this.cs"]),
            new("Preprocessor", ["meta.preprocessor.cs", "comment.block"]),
            new(
                "Interpolation",
                [
                    "punctuation.definition.interpolation.begin.cs",
                    "punctuation.definition.template-expression",
                ]
            ),
            new("Code", ["source.cs"], Plain: true),
        ]
    );

    public static readonly ThemedHighlighting Yaml = new(
        "Yaml.xshd",
        [
            new("Comment", ["comment.line.number-sign.yaml"]),
            new("Key", ["entity.name.tag.yaml", "variable.parameter", "support.function"]),
            new("String", ["string.quoted.double.yaml"]),
            new("Number", ["constant.numeric.yaml"]),
            new("Literal", ["constant.language.yaml"]),
            new(
                "Punctuation",
                ["punctuation.definition.block.sequence.item.yaml", "keyword.control"]
            ),
            new("Anchor", ["entity.name.type.anchor.yaml", "storage.type"]),
        ]
    );

    public static readonly ThemedHighlighting Css = new(
        "Css.xshd",
        [
            new("Comment", ["comment.block.css"]),
            new("Selector", ["entity.name.tag.css", "storage.type"]),
            new("Pseudo", ["entity.other.attribute-name.pseudo-class.css", "keyword.control"]),
            new("AtRule", ["keyword.control.at-rule.css"]),
            new(
                "Property",
                ["support.type.property-name.css", "variable.parameter", "support.function"]
            ),
            new("String", ["string.quoted.double.css"]),
            new("Number", ["constant.numeric.css"]),
            new("Function", ["support.function.misc.css"]),
            new("Important", ["keyword.other.important.css"], Bold: true),
        ]
    );

    public static readonly ThemedHighlighting Json = new(
        "Json.xshd",
        [
            new(
                "Property",
                ["support.type.property-name.json", "variable.parameter", "support.function"]
            ),
            new("String", ["string.quoted.double.json"]),
            new("Number", ["constant.numeric.json"]),
            new("Literal", ["constant.language.json"]),
            new("Comment", ["comment.line.double-slash.json"]),
        ]
    );

    // Six colours that most themes keep apart, one per column, starting with plain text.
    public static readonly ThemedHighlighting Csv = new(
        "Csv.xshd",
        [
            new("Column1", ["source.csv"], Plain: true),
            new("Column2", ["keyword.control"]),
            new("Column3", ["string.quoted"]),
            new("Column4", ["constant.numeric"]),
            new("Column5", ["storage.type"]),
            new("Column6", ["support.function"]),
            new("Separator", ["punctuation.separator.csv"], Plain: true),
        ]
    );

    public static readonly ThemedHighlighting Xml = new(
        "Xml.xshd",
        [
            new("Comment", ["comment.block.xml"]),
            new("Tag", ["entity.name.tag.xml", "storage.type"]),
            new(
                "Attribute",
                ["entity.other.attribute-name.xml", "variable.parameter", "support.function"]
            ),
            new("Value", ["string.quoted.double.xml"]),
            new("Entity", ["constant.character.entity.xml", "constant.language"]),
            new("Declaration", ["meta.tag.preprocessor.xml", "comment.block"]),
            new("CData", ["string.unquoted.cdata.xml", "string.quoted"]),
        ]
    );

    private static readonly Dictionary<string, ThemedHighlighting> ByExtension = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        [".smolt"] = Smolt,
        [".lox"] = Smolt,
        [".md"] = Markdown,
        [".markdown"] = Markdown,
        [".html"] = Html,
        [".htm"] = Html,
        [".js"] = JavaScript,
        [".mjs"] = JavaScript,
        [".cjs"] = JavaScript,
        [".ts"] = TypeScript,
        [".mts"] = TypeScript,
        [".cts"] = TypeScript,
        [".tsx"] = TypeScript,
        [".css"] = Css,
        [".cs"] = CSharp,
        [".csx"] = CSharp,
        [".yaml"] = Yaml,
        [".yml"] = Yaml,
        [".json"] = Json,
        [".jsonc"] = Json,
        [".csv"] = Csv,
        [".xml"] = Xml,
        [".svg"] = Xml,
        [".xaml"] = Xml,
        [".axaml"] = Xml,
        [".xshd"] = Xml,
        [".csproj"] = Xml,
        [".props"] = Xml,
        [".targets"] = Xml,
        [".slnx"] = Xml,
        [".config"] = Xml,
        [".resx"] = Xml,
        [".xsd"] = Xml,
        [".xsl"] = Xml,
        [".xslt"] = Xml,
        [".plist"] = Xml,
        [".tmtheme"] = Xml,
    };

    // Rules other rules use by name: HTML's <script> and <style> import "JavaScript/" and "CSS/".
    private static readonly Dictionary<string, ThemedHighlighting> ByName = new()
    {
        ["JavaScript"] = JavaScript,
        ["CSS"] = Css,
    };

    private readonly string resource;
    private readonly Dictionary<string, HighlightRole> roles;
    private readonly ConditionalWeakTable<ColorTheme, IHighlightingDefinition> byTheme = [];
    private IHighlightingDefinition? definition;

    private ThemedHighlighting(string file, IEnumerable<HighlightRole> roles)
    {
        resource = "SmoltEditor.Assets." + file;
        this.roles = roles.ToDictionary(r => r.Name);
    }

    /// <summary>The rules for a saved file's extension; null for files shown as plain text.</summary>
    public static ThemedHighlighting? ForExtension(string? extension) =>
        extension != null && ByExtension.TryGetValue(extension, out ThemedHighlighting? rules)
            ? rules
            : null;

    /// <summary>What each of the rules' colours stands for, by colour name.</summary>
    public IReadOnlyDictionary<string, HighlightRole> Roles => roles;

    /// <summary>The rules with the colours they were written with (those of Smolt Dark).</summary>
    public IHighlightingDefinition Definition => definition ??= Load(Rules(), null);

    /// <summary>The rules coloured by a theme.</summary>
    public IHighlightingDefinition For(ThemePalette palette)
    {
        lock (byTheme)
        {
            if (!byTheme.TryGetValue(palette.Theme, out IHighlightingDefinition? themed))
            {
                themed = Load(Recolour(Rules(), palette), palette);
                byTheme.Add(palette.Theme, themed);
            }

            return themed;
        }
    }

    /// <summary>How a theme draws one of the rules' colours.</summary>
    public TokenStyle StyleOf(HighlightRole role, ThemePalette palette)
    {
        if (role.Plain)
            return new TokenStyle(palette.EditorText, role.Bold, role.Italic, false);

        TokenStyle style = role.Scopes.Select(palette.Theme.Style)
            .FirstOrDefault(s => s.Foreground != null)
            ?? new TokenStyle(palette.EditorText, false, false, false);
        return style with { Bold = style.Bold || role.Bold, Italic = style.Italic || role.Italic };
    }

    private XDocument Rules()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)!;
        return XDocument.Load(stream);
    }

    private XDocument Recolour(XDocument rules, ThemePalette palette)
    {
        XNamespace ns = rules.Root!.Name.Namespace;
        foreach (XElement color in rules.Root.Elements(ns + "Color"))
        {
            if (!roles.TryGetValue((string)color.Attribute("name")!, out HighlightRole? role))
                continue;

            TokenStyle style = StyleOf(role, palette);
            string css = ThemeReader.FormatColor(style.Foreground!.Value);
            // xshd wants alpha first
            color.SetAttributeValue(
                "foreground",
                css.Length == 9 ? "#" + css[7..] + css[1..7] : css
            );
            color.SetAttributeValue("fontWeight", style.Bold ? "bold" : null);
            color.SetAttributeValue("fontStyle", style.Italic ? "italic" : null);
            color.SetAttributeValue("underline", style.Underline ? "true" : null);
        }

        return rules;
    }

    private static IHighlightingDefinition Load(XDocument rules, ThemePalette? palette)
    {
        using XmlReader reader = rules.CreateReader();
        return HighlightingLoader.Load(reader, new Resolver(palette));
    }

    /// <summary>Finds the rules one file imports from another, coloured by the same theme.</summary>
    private sealed class Resolver(ThemePalette? palette) : IHighlightingDefinitionReferenceResolver
    {
        public IHighlightingDefinition? GetDefinition(string name) =>
            ByName.TryGetValue(name, out ThemedHighlighting? rules)
                ? palette == null
                    ? rules.Definition
                    : rules.For(palette)
                : HighlightingManager.Instance.GetDefinition(name);
    }
}
