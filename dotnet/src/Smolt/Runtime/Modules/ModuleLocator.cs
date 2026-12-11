namespace Smolt.Runtime;

/// <summary>
/// Finds the file an import names. A path with a folder in it, such as "lib/shapes.smolt",
/// starts from the importing script's folder. A bare name is looked for in the script's
/// folder, then a "modules" folder beside the script, then the user's modules folder
/// (%AppData%\Smolt\modules on Windows), then each folder on SMOLT_PATH. A name without
/// ".smolt" or ".dll" is tried with each, so import "json-tools" finds json-tools.smolt or
/// json-tools.dll.
/// </summary>
/// <param name="userFolder">The user's modules folder; null for none.</param>
/// <param name="pathFolders">The folders from SMOLT_PATH.</param>
public sealed class ModuleLocator(string? userFolder, IReadOnlyList<string> pathFolders)
{
    public const string ScriptExtension = ".smolt";
    public const string AssemblyExtension = ".dll";

    /// <summary>The folders named by SMOLT_PATH, separated as PATH is (';' on Windows, ':' elsewhere).</summary>
    public const string PathVariable = "SMOLT_PATH";

    /// <summary>Searches the user's modules folder and SMOLT_PATH, as they are now.</summary>
    public static ModuleLocator FromEnvironment()
    {
        string appData = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData);
        string? path = System.Environment.GetEnvironmentVariable(PathVariable);
        return new ModuleLocator(
            appData.Length == 0 ? null : System.IO.Path.Combine(appData, "Smolt", "modules"),
            path?.Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? []);
    }

    public string? UserFolder { get; } = userFolder;

    public IReadOnlyList<string> PathFolders { get; } = pathFolders;

    public static bool IsAssembly(string path) =>
        System.IO.Path.GetExtension(path).Equals(AssemblyExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for "shapes" or "shapes.smolt", which are looked for; false for "lib/shapes.smolt".</summary>
    public static bool IsBareName(string written) =>
        written.Length > 0 && written.IndexOfAny(['/', '\\']) < 0 && !System.IO.Path.IsPathRooted(written);

    /// <summary>The folders a bare name is looked for in, in order.</summary>
    /// <param name="scriptFolder">The importing script's folder; null if it hasn't one.</param>
    public IEnumerable<string> SearchFolders(string? scriptFolder)
    {
        if (scriptFolder != null)
        {
            yield return scriptFolder;
            yield return System.IO.Path.Combine(scriptFolder, "modules");
        }

        if (UserFolder != null)
            yield return UserFolder;

        foreach (string folder in PathFolders)
            yield return folder;
    }

    /// <summary>The full path of the file an import names, or null if a bare name isn't found.</summary>
    /// <param name="exists">Whether a file is there; by default, whether it is on disk.</param>
    public string? Find(string written, string? scriptFolder, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        if (!IsBareName(written))
            return scriptFolder == null && !System.IO.Path.IsPathRooted(written) ? null : System.IO.Path.GetFullPath(written, scriptFolder ?? "");

        string[] names = HasModuleExtension(written)
            ? [written]
            : [written + ScriptExtension, written + AssemblyExtension];

        foreach (string folder in SearchFolders(scriptFolder))
        {
            foreach (string name in names)
            {
                string candidate = System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, name));
                if (exists(candidate))
                    return candidate;
            }
        }

        return null;
    }

    /// <summary>Why a bare name wasn't found, naming where it was looked for.</summary>
    public string NotFound(string written, string? scriptFolder) =>
        $"Can't find the module '{written}'. Looked in {string.Join(", ", SearchFolders(scriptFolder))}.";

    private static bool HasModuleExtension(string name) =>
        name.EndsWith(ScriptExtension, StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(AssemblyExtension, StringComparison.OrdinalIgnoreCase);
}
