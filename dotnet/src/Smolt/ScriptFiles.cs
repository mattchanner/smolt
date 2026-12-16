using Smolt.Modules;
using Smolt.Runtime;

namespace Smolt;

/// <summary>
/// What a script's <c>File</c> and <c>Dir</c> may reach, set as <see cref="SmoltLang.Files"/>:
/// <c>ScriptFiles.Within(root)</c> keeps them inside one folder, and <c>readOnly</c> refuses
/// anything that writes, moves or deletes. A path outside the folder, or a link inside it that
/// leads out, is refused as imports are under <see cref="ModuleLocator.Within"/>.
/// </summary>
public sealed class ScriptFiles
{
    private readonly ModuleLocator within;

    private ScriptFiles(string root, bool readOnly)
    {
        within = ModuleLocator.Within(root);
        ReadOnly = readOnly;
    }

    /// <summary>Files inside the folder only, and only read when <paramref name="readOnly"/> is true.</summary>
    public static ScriptFiles Within(string root, bool readOnly = false) => new(root, readOnly);

    /// <summary>The folder scripts' files must be in, as a full path.</summary>
    public string Root => within.Root!;

    /// <summary>True when scripts may only read files and list folders.</summary>
    public bool ReadOnly { get; }

    /// <summary>Refuses a full path the script may not use, saying so with the path as written.</summary>
    internal void Check(string full, string written, bool write)
    {
        bool isRoot = string.Equals(
            Path.TrimEndingDirectorySeparator(full),
            Root,
            OperatingSystem.IsLinux()
                ? StringComparison.Ordinal
                : StringComparison.OrdinalIgnoreCase
        );
        if (!isRoot && !within.Allows(full))
            throw new ScriptError($"'{written}' is outside the folder this script may use.");
        if (write && ReadOnly)
            throw new ScriptError($"Can't change '{written}': this script may only read files.");
    }
}
