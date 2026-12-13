using System.Reflection;

namespace SmoltEditor.Theming;

/// <summary>A theme the editor can offer: one that comes with it, or one the user imported.</summary>
/// <param name="Id">"smolt-dark" for a built-in theme; "user:" and the file name for an imported one.</param>
public sealed record ThemeEntry(string Id, string Name, bool IsDark, bool IsBuiltIn)
{
    public override string ToString() => Name;
}

/// <summary>
/// The built-in themes, and the user's imported ones in a folder of their own. Importing
/// reads a VS Code or TextMate theme and saves it there as a self-contained VS Code theme.
/// </summary>
public sealed class ThemeCatalog(string? userFolder)
{
    public const string DefaultId = "smolt-dark";
    private const string UserPrefix = "user:";
    private const string ResourcePrefix = "SmoltEditor.Assets.Themes.";

    // The order the built-in themes are listed in.
    private static readonly string[] BuiltInIds =
    [
        "smolt-dark",
        "smolt-light",
        "dark-plus",
        "light-plus",
        "monokai",
        "one-dark",
        "dracula",
        "solarized-dark",
        "solarized-light",
    ];

    private static readonly Dictionary<string, ColorTheme> BuiltInThemes = [];

    /// <summary>Themes imported into SmoltEditor\Themes in the user's application data folder.</summary>
    public static ThemeCatalog ForCurrentUser() =>
        new(
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SmoltEditor",
                "Themes"
            )
        );

    /// <summary>Where imported themes are kept; null when importing isn't possible (as in tests).</summary>
    public string? UserFolder { get; } = userFolder;

    /// <summary>The built-in themes, then the imported ones by name. An imported theme that can't be read is left out.</summary>
    public IReadOnlyList<ThemeEntry> List()
    {
        List<ThemeEntry> entries = BuiltInIds
            .Select(id => (Id: id, Theme: BuiltIn(id)))
            .Select(t => new ThemeEntry(t.Id, t.Theme.Name, t.Theme.IsDark, IsBuiltIn: true))
            .ToList();

        if (UserFolder == null || !Directory.Exists(UserFolder))
            return entries;

        List<ThemeEntry> imported = [];
        foreach (string file in Directory.EnumerateFiles(UserFolder, "*.json"))
        {
            try
            {
                ColorTheme theme = ThemeReader.Read(file);
                imported.Add(
                    new ThemeEntry(
                        UserPrefix + Path.GetFileName(file),
                        theme.Name,
                        theme.IsDark,
                        IsBuiltIn: false
                    )
                );
            }
            catch (ThemeFormatException)
            {
                // A broken file in the folder shouldn't stop the others from being offered.
            }
        }

        entries.AddRange(imported.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase));
        return entries;
    }

    /// <summary>The theme with this id, or the default theme when it is missing or can't be read.</summary>
    public ColorTheme Load(string? id)
    {
        if (id != null && BuiltInIds.Contains(id))
            return BuiltIn(id);

        if (id != null && id.StartsWith(UserPrefix, StringComparison.Ordinal) && UserFolder != null)
        {
            string path = Path.Combine(UserFolder, id[UserPrefix.Length..]);
            try
            {
                if (File.Exists(path))
                    return ThemeReader.Read(path);
            }
            catch (ThemeFormatException)
            {
                // Fall back to the default below.
            }
        }

        return BuiltIn(DefaultId);
    }

    /// <summary>
    /// Reads a VS Code (.json) or TextMate (.tmTheme) theme and saves it among the imported
    /// themes, replacing an earlier import with the same name.
    /// </summary>
    /// <exception cref="ThemeFormatException">The file isn't a theme that can be read.</exception>
    public ThemeEntry Import(string path)
    {
        if (UserFolder == null)
            throw new InvalidOperationException("This catalog has no folder for imported themes.");

        ColorTheme theme = ThemeReader.Read(path);
        if (theme.Rules.Count == 0 && theme.Colors.Count == 0)
            throw new ThemeFormatException($"{Path.GetFileName(path)} has no colours in it.");

        Directory.CreateDirectory(UserFolder);
        string fileName = FileNameFor(theme.Name) + ".json";
        File.WriteAllText(Path.Combine(UserFolder, fileName), ThemeReader.ToVsCodeJson(theme));
        return new ThemeEntry(UserPrefix + fileName, theme.Name, theme.IsDark, IsBuiltIn: false);
    }

    /// <summary>Deletes an imported theme. Built-in themes can't be removed.</summary>
    public void Remove(ThemeEntry entry)
    {
        if (
            entry.IsBuiltIn
            || UserFolder == null
            || !entry.Id.StartsWith(UserPrefix, StringComparison.Ordinal)
        )
            return;

        string path = Path.Combine(UserFolder, entry.Id[UserPrefix.Length..]);
        if (File.Exists(path))
            File.Delete(path);
    }

    private static string FileNameFor(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string safe = new(name.Select(c => invalid.Contains(c) ? '-' : c).ToArray());
        return safe.Trim().Length == 0 ? "theme" : safe.Trim();
    }

    private static ColorTheme BuiltIn(string id)
    {
        lock (BuiltInThemes)
        {
            if (BuiltInThemes.TryGetValue(id, out ColorTheme? theme))
                return theme;

            using Stream stream = Assembly
                .GetExecutingAssembly()
                .GetManifestResourceStream(ResourcePrefix + id + ".json")
                ?? throw new InvalidOperationException($"The built-in theme '{id}' is missing.");
            using StreamReader reader = new(stream);
            theme = ThemeReader.ReadVsCode(reader.ReadToEnd(), id);
            BuiltInThemes[id] = theme;
            return theme;
        }
    }
}
