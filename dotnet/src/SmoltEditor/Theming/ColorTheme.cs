using Avalonia.Media;

namespace SmoltEditor.Theming;

/// <summary>
/// A colour theme in the shape VS Code and TextMate themes share: colours for parts of the
/// window, keyed by VS Code's names ("editor.background", "sideBar.background"), and token
/// rules that colour code by TextMate scope ("keyword.control", "string.quoted").
/// </summary>
public sealed class ColorTheme(
    string name,
    bool isDark,
    IReadOnlyDictionary<string, Color> colors,
    IReadOnlyList<TokenRule> rules
)
{
    public string Name { get; } = name;

    /// <summary>Whether the theme is dark, which picks the window's light or dark controls.</summary>
    public bool IsDark { get; } = isDark;

    /// <summary>Window colours by VS Code key.</summary>
    public IReadOnlyDictionary<string, Color> Colors { get; } = colors;

    /// <summary>Token rules in the theme's order: a later rule wins over an earlier one that matches as well.</summary>
    public IReadOnlyList<TokenRule> Rules { get; } = rules;

    /// <summary>A window colour, or null when the theme doesn't set it.</summary>
    public Color? Color(string key) => Colors.TryGetValue(key, out Color color) ? color : null;

    /// <summary>
    /// The style of a token with the given scope, such as "keyword.control.smolt". As in
    /// TextMate, a selector matches a scope it is a dot-separated prefix of, the longest
    /// selector that matches wins, and each part of the style (colour, bold, italic) comes
    /// from the best rule that sets it.
    /// </summary>
    public TokenStyle Style(string scope)
    {
        Color? foreground = null;
        bool? bold = null,
            italic = null,
            underline = null;
        int foregroundScore = -1,
            fontScore = -1;

        foreach (TokenRule rule in Rules)
        {
            int score = rule.Selectors.Select(s => MatchScore(s, scope)).DefaultIfEmpty(-1).Max();
            if (rule.Selectors.Count == 0)
                score = 0; // the theme's defaults
            if (score < 0)
                continue;

            if (rule.Foreground != null && score >= foregroundScore)
            {
                foreground = rule.Foreground;
                foregroundScore = score;
            }

            if (rule.FontStyle != null && score >= fontScore)
            {
                bold = rule.FontStyle.Contains("bold", StringComparison.Ordinal);
                italic = rule.FontStyle.Contains("italic", StringComparison.Ordinal);
                underline = rule.FontStyle.Contains("underline", StringComparison.Ordinal);
                fontScore = score;
            }
        }

        return new TokenStyle(foreground, bold ?? false, italic ?? false, underline ?? false);
    }

    /// <summary>
    /// How specifically a selector matches a scope: the number of dot-separated parts it has,
    /// or -1 if it doesn't match. A selector naming parent scopes ("source.js string") is
    /// judged by its last part, since Smolt's tokens have no parent scopes to compare.
    /// </summary>
    private static int MatchScore(string selector, string scope)
    {
        // "a - b" means a but not inside b; Smolt's tokens are never inside anything.
        string last = selector;
        int exclusion = last.IndexOf(" - ", StringComparison.Ordinal);
        if (exclusion >= 0)
            last = last[..exclusion];

        last = last.Trim();
        int space = last.LastIndexOf(' ');
        if (space >= 0)
            last = last[(space + 1)..];

        if (last.Length == 0)
            return -1;
        if (scope == last || scope.StartsWith(last + ".", StringComparison.Ordinal))
            return last.Count(c => c == '.') + 1;
        return -1;
    }
}

/// <summary>One token colour rule: the scopes it applies to and how to draw them.</summary>
/// <param name="Selectors">Scope selectors, such as "string" or "keyword.control"; empty for the theme's defaults.</param>
/// <param name="FontStyle">"bold", "italic", "underline", a combination of them, or "" to clear them.</param>
public sealed record TokenRule(
    IReadOnlyList<string> Selectors,
    Color? Foreground,
    string? FontStyle
);

public sealed record TokenStyle(Color? Foreground, bool Bold, bool Italic, bool Underline);
