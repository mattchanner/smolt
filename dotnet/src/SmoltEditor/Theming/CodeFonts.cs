using Avalonia.Media;

namespace SmoltEditor.Theming;

/// <summary>The fonts worth offering for code: the installed ones whose characters all have the same width.</summary>
public static class CodeFonts
{
    private static IReadOnlyList<string>? installed;

    public static IReadOnlyList<string> Installed() => installed ??= Find();

    private static IReadOnlyList<string> Find()
    {
        try
        {
            return FontManager
                .Current.SystemFonts.Select(f => f.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(IsFixedWidth)
                .Order(StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException)
        {
            return [];
        }
    }

    private static bool IsFixedWidth(string family)
    {
        try
        {
            return FontManager.Current.TryGetGlyphTypeface(
                    new Typeface(family),
                    out GlyphTypeface? glyphs
                ) && (glyphs.Metrics.IsFixedPitch || SameWidths(glyphs, "iW.m"));
        }
        catch (Exception e)
            when (e is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    // Not every fixed-width font says so in its metrics, so compare a narrow and a wide letter.
    private static bool SameWidths(GlyphTypeface glyphs, string sample)
    {
        HashSet<ushort> widths = [];
        foreach (char c in sample)
        {
            if (
                !glyphs.CharacterToGlyphMap.ContainsGlyph(c)
                || !glyphs.TryGetHorizontalGlyphAdvance(
                    glyphs.CharacterToGlyphMap.GetGlyph(c),
                    out ushort width
                )
            )
                return false;
            widths.Add(width);
        }

        return widths.Count == 1;
    }
}
