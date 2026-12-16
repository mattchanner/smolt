using Smolt.Modules;

namespace Smolt.StandardLibrary;

[SmoltModule("Dir")]
[Doc(
    "Folders: what is in them, and making and deleting them. Relative paths start from the script's folder."
)]
public static class DirModule
{
    [Doc("Returns the names of the files and folders in a folder, sorted.")]
    public static List<string> List(IScriptContext script, string path) =>
        FileModule.Io(script, path, "list", full =>
            Directory
                .EnumerateFileSystemEntries(full)
                .Select(entry => Path.GetFileName(entry))
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList()
        );

    [Doc(
        "Returns the full paths of the files in a folder, sorted, optionally only those matching a pattern such as \"*.json\" (* is any text, ? any one character). With recursive true, files in the folders below are included too."
    )]
    public static List<string> Files(
        IScriptContext script,
        string path,
        string pattern = "*",
        bool recursive = false
    ) =>
        FileModule.Io(script, path, "list", full =>
            Directory
                .EnumerateFiles(
                    full,
                    pattern,
                    recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly
                )
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList()
        );

    [Doc(
        "Makes a folder, and any folders above it that are missing. A folder that is already there is not an error."
    )]
    public static void Create(IScriptContext script, string path) =>
        FileModule.Io(script, path, "create", full => Directory.CreateDirectory(full));

    [Doc(
        "Deletes a folder. It must be empty, unless recursive is true, which deletes everything in it. A folder that isn't there is not an error."
    )]
    public static void Delete(IScriptContext script, string path, bool recursive = false) =>
        FileModule.Io(script, path, "delete", full =>
        {
            if (Directory.Exists(full))
                Directory.Delete(full, recursive);
            return 0;
        });

    [Doc("Returns true if the folder exists.")]
    public static bool Exists(IScriptContext script, string path) =>
        Directory.Exists(FileModule.Allowed(script, path, write: false));
}
