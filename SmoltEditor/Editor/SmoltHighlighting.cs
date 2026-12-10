using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml;
using System.Xml.Linq;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;
using SmoltEditor.Theming;

namespace SmoltEditor.Editor;

/// <summary>
/// The rules for highlighting Smolt (Assets/Smolt.xshd), coloured by a theme. Each colour the
/// rules name stands for a TextMate scope, which the theme's token rules colour.
/// </summary>
public static class SmoltHighlighting
{
    /// <summary>The scope each of Smolt.xshd's colours stands for.</summary>
    public static readonly IReadOnlyDictionary<string, string> Scopes = new Dictionary<string, string>
    {
        ["Comment"] = "comment.line.double-slash.smolt",
        ["String"] = "string.quoted.double.smolt",
        ["Number"] = "constant.numeric.smolt",
        ["Keyword"] = "keyword.control.smolt",
        ["Declaration"] = "storage.type.smolt",
        ["Literal"] = "constant.language.smolt",
        ["SelfBase"] = "variable.language.smolt",
        ["FunctionName"] = "entity.name.function.smolt",
        ["Builtin"] = "support.function.smolt",
        ["Interpolation"] = "punctuation.definition.template-expression.smolt",
        // Code inside ${...}: drawn as plain code rather than in the string's colour.
        ["Code"] = "source.smolt"
    };

    private static readonly ConditionalWeakTable<ColorTheme, IHighlightingDefinition> ByTheme = [];
    private static IHighlightingDefinition? definition;

    /// <summary>The rules with the colours they were written with (those of Smolt Dark).</summary>
    public static IHighlightingDefinition Definition => definition ??= Load(Rules());

    /// <summary>The rules coloured by a theme.</summary>
    public static IHighlightingDefinition For(ThemePalette palette)
    {
        lock (ByTheme)
        {
            if (!ByTheme.TryGetValue(palette.Theme, out IHighlightingDefinition? themed))
            {
                themed = Load(Recolour(Rules(), palette));
                ByTheme.Add(palette.Theme, themed);
            }

            return themed;
        }
    }

    private static XDocument Rules()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SmoltEditor.Assets.Smolt.xshd")!;
        return XDocument.Load(stream);
    }

    private static XDocument Recolour(XDocument rules, ThemePalette palette)
    {
        XNamespace ns = rules.Root!.Name.Namespace;
        foreach (XElement color in rules.Root.Elements(ns + "Color"))
        {
            string name = (string)color.Attribute("name")!;
            if (!Scopes.TryGetValue(name, out string? scope))
                continue;

            TokenStyle style = name == "Code"
                ? new TokenStyle(palette.EditorText, false, false, false)
                : palette.Style(scope);
            color.SetAttributeValue("foreground", ThemeReader.FormatColor(style.Foreground!.Value) is var css && css.Length == 9
                ? "#" + css[7..] + css[1..7] // xshd wants alpha first
                : ThemeReader.FormatColor(style.Foreground.Value));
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
