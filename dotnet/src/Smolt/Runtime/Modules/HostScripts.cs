namespace Smolt.Runtime;

/// <summary>
/// Scripts a host gives by name (<see cref="SmoltLang.AddScript"/>), such as shared rules kept in
/// a database: <c>import "common/tax" as tax</c> finds one before looking on disk, wherever the
/// importing file is. Each is given a path of its own under <see cref="Root"/>, a folder that
/// isn't on disk, which its errors and the debugger name it by.
/// </summary>
public sealed class HostScripts
{
    private readonly Dictionary<string, string> byPath = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The folder the host's scripts are given paths in; a name no folder on disk has.</summary>
    public static string Root { get; } =
        Path.GetFullPath(Path.Combine(Path.GetPathRoot(Path.GetFullPath("."))!, "<host scripts>"));

    /// <summary>Adds a script, or replaces the one of that name. The name may leave out ".smolt".</summary>
    public void Add(string name, string source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(source);
        lock (byPath)
            byPath[PathFor(name)] = source;
    }

    /// <summary>The path of the host's script an import names, or null when the host gave none of that name.</summary>
    public string? PathOf(string written)
    {
        if (string.IsNullOrWhiteSpace(written))
            return null;
        string path = PathFor(written);
        lock (byPath)
            return byPath.ContainsKey(path) ? path : null;
    }

    /// <summary>The text of the host's script at a path, or null when the path isn't one of them.</summary>
    public string? Read(string path)
    {
        lock (byPath)
            return byPath.GetValueOrDefault(path);
    }

    /// <summary>Whether a path is one this gives its scripts.</summary>
    public static bool IsHostPath(string path) =>
        path.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static string PathFor(string name)
    {
        string trimmed = name.Trim().Replace('\\', '/').TrimStart('/');
        if (!trimmed.EndsWith(ModuleLocator.ScriptExtension, StringComparison.OrdinalIgnoreCase))
            trimmed += ModuleLocator.ScriptExtension;
        return Path.GetFullPath(Path.Combine(Root, trimmed));
    }
}
