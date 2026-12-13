namespace SmoltEditor.ViewModels;

/// <summary>One occurrence of a name in the References panel.</summary>
/// <param name="Preview">The line's text, trimmed.</param>
/// <param name="File">The imported file the occurrence is in; null for the script itself.</param>
public record ReferenceItem(int Line, int Column, int Length, string Preview, string? File = null)
{
    public string Location =>
        File == null ? $"Ln {Line}, Col {Column}" : $"{Path.GetFileName(File)}, Ln {Line}";
}
