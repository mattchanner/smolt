using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Avalonia.Media;

namespace SmoltEditor.Theming;

/// <summary>A theme file that can't be read, with a message saying why.</summary>
public sealed class ThemeFormatException(string message, Exception? inner = null)
    : Exception(message, inner);

/// <summary>
/// Reads colour themes in the two common formats: VS Code's JSON themes (with "colors" and
/// "tokenColors", comments and trailing commas allowed, and "include" of a base theme) and
/// TextMate's .tmTheme property lists, which Sublime Text and many older editors use too.
/// </summary>
public static class ThemeReader
{
    private const int MaxIncludeDepth = 8;

    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Reads a theme file, going by its extension and then its first character.</summary>
    public static ColorTheme Read(string path) => Read(path, 0);

    private static ColorTheme Read(string path, int depth)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ThemeFormatException(
                $"{Path.GetFileName(path)} can't be read: {e.Message}",
                e
            );
        }

        string name = Path.GetFileNameWithoutExtension(path);
        return IsPropertyList(path, text)
            ? ReadTmTheme(text, name)
            : ReadVsCode(text, name, Path.GetDirectoryName(path), depth);
    }

    private static bool IsPropertyList(string path, string text) =>
        Path.GetExtension(path).ToLowerInvariant() is ".tmtheme" or ".plist" or ".xml"
        || text.TrimStart().StartsWith('<');

    // ---- VS Code ----

    /// <summary>Reads a VS Code colour theme.</summary>
    /// <param name="folder">Where the file is, for an "include" of another theme; null to ignore includes.</param>
    public static ColorTheme ReadVsCode(string json, string fallbackName, string? folder = null) =>
        ReadVsCode(json, fallbackName, folder, 0);

    private static ColorTheme ReadVsCode(
        string json,
        string fallbackName,
        string? folder,
        int depth
    )
    {
        JsonObject root;
        try
        {
            root =
                JsonNode.Parse(json, documentOptions: JsonOptions) as JsonObject
                ?? throw new ThemeFormatException("A VS Code theme must be a JSON object.");
        }
        catch (JsonException e)
        {
            throw new ThemeFormatException($"This isn't valid JSON: {e.Message}", e);
        }

        Dictionary<string, Color> colors = [];
        List<TokenRule> rules = [];
        bool? isDark = DarkFromType(Text(root["type"]));

        // A theme can build on another one ("include": "./dark_vs.json").
        if (Text(root["include"]) is { } include && folder != null && depth < MaxIncludeDepth)
        {
            ColorTheme baseTheme = Read(Path.Combine(folder, include), depth + 1);
            foreach ((string key, Color color) in baseTheme.Colors)
                colors[key] = color;
            rules.AddRange(baseTheme.Rules);
            isDark ??= baseTheme.IsDark;
        }

        if (root["colors"] is JsonObject colorObject)
        {
            foreach ((string key, JsonNode? value) in colorObject)
            {
                if (ParseColor(Text(value)) is { } color)
                    colors[key] = color;
            }
        }

        switch (root["tokenColors"])
        {
            case JsonArray array:
                rules.AddRange(array.OfType<JsonObject>().Select(ReadRule).OfType<TokenRule>());
                break;
            // The token colours can live in a separate file, often a .tmTheme.
            case JsonValue value
                when Text(value) is { } file && folder != null && depth < MaxIncludeDepth:
                rules.AddRange(Read(Path.Combine(folder, file), depth + 1).Rules);
                break;
        }

        string name = Text(root["name"]) ?? fallbackName;
        return new ColorTheme(name, isDark ?? IsDarkBackground(colors), colors, rules);
    }

    private static TokenRule? ReadRule(JsonObject rule)
    {
        if (rule["settings"] is not JsonObject settings)
            return null;

        List<string> selectors = rule["scope"] switch
        {
            JsonArray scopes => scopes
                .Select(Text)
                .OfType<string>()
                .SelectMany(SplitSelectors)
                .ToList(),
            JsonValue scope when Text(scope) is { } text => SplitSelectors(text).ToList(),
            _ => [],
        };

        Color? foreground = ParseColor(Text(settings["foreground"]));
        string? fontStyle = Text(settings["fontStyle"]);
        return foreground == null && fontStyle == null
            ? null
            : new TokenRule(selectors, foreground, fontStyle);
    }

    private static IEnumerable<string> SplitSelectors(string selectors) =>
        selectors.Split(
            ',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static bool? DarkFromType(string? type) =>
        type?.ToLowerInvariant() switch
        {
            "dark" or "hc" or "hcdark" or "hc-black" or "vs-dark" => true,
            "light" or "hclight" or "hc-light" or "vs" => false,
            _ => null,
        };

    // ---- TextMate ----

    /// <summary>Reads a TextMate .tmTheme property list.</summary>
    public static ColorTheme ReadTmTheme(string xml, string fallbackName)
    {
        XElement plist;
        try
        {
            plist = XDocument.Parse(xml).Root
                ?? throw new ThemeFormatException("The theme file is empty.");
        }
        catch (System.Xml.XmlException e)
        {
            throw new ThemeFormatException($"This isn't a valid .tmTheme file: {e.Message}", e);
        }

        if (
            plist.Elements("dict").FirstOrDefault() is not { } rootDict
            || ReadPlist(rootDict) is not Dictionary<string, object> root
            || !root.TryGetValue("settings", out object? settingsValue)
            || settingsValue is not List<object> settings
        )
        {
            throw new ThemeFormatException("A .tmTheme file needs a list of settings.");
        }

        Dictionary<string, Color> colors = [];
        List<TokenRule> rules = [];
        foreach (Dictionary<string, object> entry in settings.OfType<Dictionary<string, object>>())
        {
            if (
                !entry.TryGetValue("settings", out object? styleValue)
                || styleValue is not Dictionary<string, object> style
            )
                continue;

            if (
                !entry.TryGetValue("scope", out object? scopeValue)
                || scopeValue is not string scope
            )
            {
                // The entry without a scope holds the editor's own colours.
                foreach ((string tmKey, string vsKey) in GlobalKeys)
                {
                    if (
                        style.TryGetValue(tmKey, out object? value)
                        && ParseColor(value as string) is { } color
                    )
                        colors[vsKey] = color;
                }

                if (colors.TryGetValue("editor.foreground", out Color foreground))
                    rules.Add(new TokenRule([], foreground, null));
                continue;
            }

            Color? ruleColor = ParseColor(style.GetValueOrDefault("foreground") as string);
            string? fontStyle = style.GetValueOrDefault("fontStyle") as string;
            if (ruleColor != null || fontStyle != null)
                rules.Add(new TokenRule(SplitSelectors(scope).ToList(), ruleColor, fontStyle));
        }

        string name = root.GetValueOrDefault("name") as string ?? fallbackName;
        return new ColorTheme(name, IsDarkBackground(colors), colors, rules);
    }

    // A .tmTheme's editor colours, and the VS Code keys they become.
    private static readonly (string TmKey, string VsKey)[] GlobalKeys =
    [
        ("background", "editor.background"),
        ("foreground", "editor.foreground"),
        ("caret", "editorCursor.foreground"),
        ("selection", "editor.selectionBackground"),
        ("lineHighlight", "editor.lineHighlightBackground"),
        ("findHighlight", "editor.findMatchHighlightBackground"),
        ("gutterForeground", "editorLineNumber.foreground"),
        ("gutter", "editorGutter.background"),
        ("invisibles", "editorWhitespace.foreground"),
    ];

    /// <summary>A property list value: a dictionary, a list or a string.</summary>
    private static object ReadPlist(XElement element)
    {
        switch (element.Name.LocalName)
        {
            case "dict":
            {
                Dictionary<string, object> dict = [];
                string? key = null;
                foreach (XElement child in element.Elements())
                {
                    if (child.Name.LocalName == "key")
                        key = child.Value;
                    else if (key != null)
                    {
                        dict[key] = ReadPlist(child);
                        key = null;
                    }
                }

                return dict;
            }
            case "array":
                return element.Elements().Select(ReadPlist).ToList();
            default:
                return element.Value.Trim();
        }
    }

    // ---- Colours ----

    /// <summary>
    /// A CSS-style colour: "#rgb", "#rgba", "#rrggbb" or "#rrggbbaa". Note that the alpha comes
    /// last, unlike Avalonia's "#aarrggbb".
    /// </summary>
    public static Color? ParseColor(string? text)
    {
        if (text == null || !text.StartsWith('#'))
            return null;

        string hex = text[1..];
        if (hex.Length is 3 or 4)
            hex = string.Concat(hex.Select(c => new string(c, 2)));
        if (
            hex.Length is not (6 or 8)
            || !uint.TryParse(
                hex,
                NumberStyles.HexNumber,
                CultureInfo.InvariantCulture,
                out uint value
            )
        )
        {
            return null;
        }

        if (hex.Length == 6)
            value = (value << 8) | 0xFF;

        return Avalonia.Media.Color.FromArgb(
            (byte)value,
            (byte)(value >> 24),
            (byte)(value >> 16),
            (byte)(value >> 8)
        );
    }

    /// <summary>The colour as CSS-style hex, alpha last and left out when opaque.</summary>
    public static string FormatColor(Color color) =>
        color.A == 255
            ? $"#{color.R:X2}{color.G:X2}{color.B:X2}"
            : $"#{color.R:X2}{color.G:X2}{color.B:X2}{color.A:X2}";

    private static bool IsDarkBackground(IReadOnlyDictionary<string, Color> colors) =>
        !colors.TryGetValue("editor.background", out Color background)
        || Luminance(background) < 0.5;

    /// <summary>Relative brightness from 0 (black) to 1 (white).</summary>
    public static double Luminance(Color color) =>
        (0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B) / 255;

    // ---- Writing ----

    /// <summary>
    /// The theme as a self-contained VS Code theme: what an imported theme is saved as, so a
    /// .tmTheme, or a theme that includes others, works without its original files.
    /// </summary>
    public static string ToVsCodeJson(ColorTheme theme)
    {
        JsonObject colors = [];
        foreach (
            (string key, Color color) in theme.Colors.OrderBy(c => c.Key, StringComparer.Ordinal)
        )
            colors[key] = FormatColor(color);

        JsonArray tokenColors = [];
        foreach (TokenRule rule in theme.Rules)
        {
            JsonObject settings = [];
            if (rule.Foreground is { } foreground)
                settings["foreground"] = FormatColor(foreground);
            if (rule.FontStyle != null)
                settings["fontStyle"] = rule.FontStyle;

            JsonObject entry = [];
            if (rule.Selectors.Count > 0)
                entry["scope"] = new JsonArray(rule.Selectors.Select(s => (JsonNode?)s).ToArray());
            entry["settings"] = settings;
            tokenColors.Add(entry);
        }

        JsonObject root = new()
        {
            ["name"] = theme.Name,
            ["type"] = theme.IsDark ? "dark" : "light",
            ["colors"] = colors,
            ["tokenColors"] = tokenColors,
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
