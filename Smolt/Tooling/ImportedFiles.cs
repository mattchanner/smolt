namespace Smolt.Tooling;

/// <summary>
/// The files a script imports, analysed for the editor so completion, hover and go to
/// definition can see into them. Each file is analysed again only when its text changes.
/// Shared by the language services of a script and the files it imports.
/// </summary>
/// <param name="readFile">Reads a file by full path; null when it can't be read. Reads from disk by default.</param>
public sealed class ImportedFiles(Func<string, string?>? readFile = null)
{
    private readonly Func<string, string?> read = readFile ?? ReadFromDisk;
    private readonly Dictionary<string, (string Text, LanguageService Service)> analysed = new(StringComparer.OrdinalIgnoreCase);
    private readonly object gate = new();

    /// <summary>The language service for a file, or null if it can't be read.</summary>
    public LanguageService? ServiceFor(string path)
    {
        string? text = read(path);
        if (text == null)
            return null;

        lock (gate)
        {
            if (analysed.TryGetValue(path, out var entry) && entry.Text == text)
                return entry.Service;

            LanguageService service = new(text, SmoltLang.Analyze(text, path), path, this);
            analysed[path] = (text, service);
            return service;
        }
    }

    private static string? ReadFromDisk(string path)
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
}
