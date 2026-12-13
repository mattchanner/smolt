using Avalonia.Data.Converters;

namespace SmoltEditor.Theming;

/// <summary>Converters for showing themes in a list.</summary>
public static class ThemeLabels
{
    /// <summary>"Imported" beside a theme the user added; nothing beside a built-in one.</summary>
    public static readonly IValueConverter Kind = new FuncValueConverter<bool, string>(isBuiltIn =>
        isBuiltIn ? "" : "Imported"
    );
}
