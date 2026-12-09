namespace SmoltEditor.ViewModels;

/// <summary>One occurrence of a name in the References panel.</summary>
/// <param name="Preview">The line's text, trimmed.</param>
public record ReferenceItem(int Line, int Column, int Length, string Preview)
{
    public string Location => $"Ln {Line}, Col {Column}";
}
