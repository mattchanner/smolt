using Smolt.Modules;
using IOPath = System.IO.Path;

namespace Smolt.StandardLibrary;

[SmoltModule("Path")]
[Doc("Working with file paths as text. Nothing here looks at the disk.")]
public static class PathModule
{
    [Doc(
        "Joins parts of a path with the right separator: Path.join(\"data\", \"in.csv\") is data/in.csv, or data\\in.csv on Windows."
    )]
    public static string Join(
        string first,
        string second,
        string? third = null,
        string? fourth = null
    ) => IOPath.Combine(new[] { first, second, third, fourth }.OfType<string>().ToArray());

    [Doc(
        "Returns the file name at the end of a path, with its extension: Path.name(\"data/in.csv\") is in.csv."
    )]
    public static string Name(string path) => IOPath.GetFileName(path);

    [Doc(
        "Returns the extension with its dot, or an empty string: Path.extension(\"data/in.csv\") is .csv."
    )]
    public static string Extension(string path) => IOPath.GetExtension(path);

    [Doc(
        "Returns the folder part of a path, or nil if it has none: Path.folder(\"data/in.csv\") is data."
    )]
    public static string? Folder(string path) =>
        IOPath.GetDirectoryName(path) is { Length: > 0 } folder ? folder : null;

    [Doc("Returns the full path, starting from the script's folder when the path is relative.")]
    public static string Full(IScriptContext script, string path) => script.ResolvePath(path);
}
