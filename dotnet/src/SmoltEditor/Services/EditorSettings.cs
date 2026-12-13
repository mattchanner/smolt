using System.Text.Json;

namespace SmoltEditor.Services;

/// <summary>What the editor remembers between sessions.</summary>
public sealed record EditorSettings
{
    public const double DefaultFontSize = 14;

    /// <summary>Full paths, most recent first.</summary>
    public List<string> RecentFiles { get; init; } = [];

    /// <summary>The script's font size after zooming.</summary>
    public double EditorFontSize { get; init; } = DefaultFontSize;

    /// <summary>The script's font size chosen in Preferences, which resetting the zoom goes back to.</summary>
    public double FontSize { get; init; } = DefaultFontSize;

    /// <summary>The font family for code; null for the default code fonts.</summary>
    public string? FontFamily { get; init; }

    /// <summary>The colour theme's id (see ThemeCatalog); null for the default theme.</summary>
    public string? Theme { get; init; }

    /// <summary>The saved scripts that were open when the editor last closed, in tab order.</summary>
    public List<string> OpenFiles { get; init; } = [];

    /// <summary>Which of <see cref="OpenFiles"/> was selected.</summary>
    public string? SelectedFile { get; init; }

    public WindowLayout? Layout { get; init; }

    /// <summary>The folder the Files panel shows, if one was open.</summary>
    public string? FilesFolder { get; init; }

    /// <summary>Whether the left side, holding Files and Modules, is shown.</summary>
    public bool ShowSidePanel { get; init; } = true;

    /// <summary>Whether the Files panel, left of the script above Modules, is shown.</summary>
    public bool ShowFiles { get; init; } = true;

    /// <summary>Whether the Modules panel, left of the script, is shown.</summary>
    public bool ShowModules { get; init; } = true;

    /// <summary>Whether the Variables panel, right of the script, is shown.</summary>
    public bool ShowVariables { get; init; } = true;

    /// <summary>Whether the bottom panel (Output, Problems, References) is shown.</summary>
    public bool ShowOutput { get; init; } = true;

    /// <summary>Whether scripts are formatted each time they are saved.</summary>
    public bool FormatOnSave { get; init; }
}

/// <summary>The window's size and position, and the sizes of its panels.</summary>
/// <param name="OutputHeight">Height of the bottom panel (Output, Problems, References).</param>
/// <param name="VariablesWidth">Width of the Variables panel, right of the script.</param>
/// <param name="SideWidth">Width of the left column, which holds the Files and Modules panels.</param>
public sealed record WindowLayout(
    double Width,
    double Height,
    int X,
    int Y,
    bool IsMaximized,
    double OutputHeight,
    double VariablesWidth = 270,
    double SideWidth = 220
);

public interface ISettingsStore
{
    EditorSettings Load();

    void Save(EditorSettings settings);
}

/// <summary>Keeps settings in memory only; used by tests and wherever nothing should be written to disk.</summary>
public sealed class MemorySettingsStore : ISettingsStore
{
    public EditorSettings Current { get; private set; } = new();

    public EditorSettings Load() => Current;

    public void Save(EditorSettings settings) => Current = settings;
}

/// <summary>Keeps settings in a JSON file. A missing or unreadable file means the defaults.</summary>
public sealed class JsonSettingsStore(string path) : ISettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>settings.json in the user's application data folder, under SmoltEditor.</summary>
    public static JsonSettingsStore ForCurrentUser() =>
        ForFolder(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    /// <summary>
    /// settings.json under SmoltEditor in a folder. Settings saved before the rename, under
    /// LoxEditor, are copied across the first time, so recent scripts and the session survive.
    /// </summary>
    public static JsonSettingsStore ForFolder(string appData)
    {
        string path = Path.Combine(appData, "SmoltEditor", "settings.json");
        string old = Path.Combine(appData, "LoxEditor", "settings.json");
        if (!File.Exists(path) && File.Exists(old))
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.Copy(old, path);
            }
            catch (IOException)
            {
                // Starting with default settings is fine.
            }
        }

        return new JsonSettingsStore(path);
    }

    public EditorSettings Load()
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<EditorSettings>(File.ReadAllText(path), Options)
                    ?? new EditorSettings()
                : new EditorSettings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new EditorSettings();
        }
    }

    public void Save(EditorSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(settings, Options));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Settings are a convenience: failing to save them shouldn't interrupt editing.
        }
    }
}
