namespace Smolt;

/// <summary>
/// Readers for the text of imported scripts: given a file's full path, its text, or null when
/// there is no such file. <see cref="SmoltLang.Sources"/> takes one for runs, and
/// <see cref="Tooling.ImportedFiles"/> for the editor, so a host can have scripts and tooling see
/// drafts that aren't saved (<see cref="Overlay"/>) without copying files.
/// </summary>
public static class ScriptSources
{
    /// <summary>Reads a file from disk; null when it isn't there or can't be read.</summary>
    public static string? FromDisk(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// A reader that gives each draft's text for its path and reads every other file with
    /// <paramref name="under"/>. Paths are compared as full paths, ignoring case as imports do.
    /// The drafts are copied, so changing the dictionary afterwards changes nothing.
    /// </summary>
    /// <param name="drafts">Text by path; a relative path is taken from the current directory.</param>
    /// <param name="under">Reads the files that aren't drafts; <see cref="FromDisk"/> when null.</param>
    public static Func<string, string?> Overlay(
        IEnumerable<KeyValuePair<string, string>> drafts,
        Func<string, string?>? under = null
    )
    {
        Dictionary<string, string> texts = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string path, string text) in drafts)
            texts[Path.GetFullPath(path)] = text;

        Func<string, string?> rest = under ?? FromDisk;
        return path =>
            texts.TryGetValue(Path.GetFullPath(path), out string? text) ? text : rest(path);
    }
}
