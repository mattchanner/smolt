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
public sealed record HighlightRole(string Name, string[] Scopes, bool Plain = false, bool Bold = false, bool Italic = false);

/// <summary>
/// Rules for highlighting one kind of file (an .xshd file in Assets), coloured by a theme.
/// Smolt scripts, Markdown and HTML have rules; other files are shown as plain text.
/// </summary>
public sealed class ThemedHighlighting
{
    public static readonly ThemedHighlighting Smolt = new("Smolt.xshd",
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
        new("Code", ["source.smolt"], Plain: true)
    ]);

    // Themes made only for code often have no colours for markup, so most roles fall back to
    // a code scope that every theme colours: a heading to a keyword, a quote to a comment.

    public static readonly ThemedHighlighting Markdown = new("Markdown.xshd",
    [
        new("Heading", ["markup.heading.markdown", "keyword.control"], Bold: true),
        new("Bold", ["markup.bold.markdown"], Bold: true),
        new("Italic", ["markup.italic.markdown"], Italic: true),
        new("Code", ["markup.inline.raw.string.markdown", "markup.fenced_code.block.markdown", "string.quoted"]),
        new("Quote", ["markup.quote.markdown", "comment.block"]),
        new("List", ["punctuation.definition.list.begin.markdown", "constant.numeric"]),
        new("Link", ["markup.underline.link.markdown", "support.function"]),
        new("Rule", ["meta.separator.markdown", "comment.block"]),
        new("Tag", ["entity.name.tag.html", "storage.type"]),
        new("Comment", ["comment.block.html"])
    ]);

    public static readonly ThemedHighlighting Html = new("Html.xshd",
    [
        new("Comment", ["comment.block.html"]),
        new("Tag", ["entity.name.tag.html", "storage.type"]),
        new("Attribute", ["entity.other.attribute-name.html", "variable.parameter", "support.function"]),
        new("Value", ["string.quoted.double.html"]),
        new("Entity", ["constant.character.entity.html", "constant.language"]),
        new("Doctype", ["meta.tag.metadata.doctype.html", "comment.block"]),
        new("Keyword", ["keyword.control.js"]),
        new("Number", ["constant.numeric.js"]),
        new("Literal", ["constant.language.js"]),
        new("Selector", ["entity.name.tag.css", "storage.type"]),
        new("Property", ["support.type.property-name.css", "variable.parameter", "support.function"])
    ]);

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
    public static ThemedHighlighting? ForExtension(string? extension) => extension?.ToLowerInvariant() switch
    {
        ".smolt" or ".lox" => Smolt,
        ".md" or ".markdown" => Markdown,
        ".html" or ".htm" => Html,
        _ => null
    };

    /// <summary>What each of the rules' colours stands for, by colour name.</summary>
    public IReadOnlyDictionary<string, HighlightRole> Roles => roles;

    /// <summary>The rules with the colours they were written with (those of Smolt Dark).</summary>
    public IHighlightingDefinition Definition => definition ??= Load(Rules());

    /// <summary>The rules coloured by a theme.</summary>
    public IHighlightingDefinition For(ThemePalette palette)
    {
        lock (byTheme)
        {
            if (!byTheme.TryGetValue(palette.Theme, out IHighlightingDefinition? themed))
            {
                themed = Load(Recolour(Rules(), palette));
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

        TokenStyle style = role.Scopes.Select(palette.Theme.Style).FirstOrDefault(s => s.Foreground != null)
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
            color.SetAttributeValue("foreground", css.Length == 9 ? "#" + css[7..] + css[1..7] : css);
            color.SetAttributeValue("fontWeight", style.Bold ? "bold" : null);
            color.SetAttributeValue("fontStyle", style.Italic ? "italic" : null);
            color.SetAttributeValue("underline", style.Underline ? "true" : null);
        }

        return rules;
    }

    private static IHighlightingDefinition Load(XDocument rules)
    {
        using XmlReader reader = rules.CreateReader();
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }
}
