using System.Text.RegularExpressions;
using Smolt;
using Smolt.Ast;
using Smolt.Runtime;
using Smolt.Tooling;

namespace ShopRules.Scripting;

/// <summary>
/// Each shop's rules files, in a folder of their own under data/rules: pricing.smolt,
/// approval.smolt, events.smolt and any helpers (lib/*.smolt) those import, and the
/// smolt-host.json that tells editors what the service gives them. Imports are read from disk
/// when a script runs; a check reads a draft in place of its file instead (RulesCheck).
/// </summary>
public sealed partial class RulesStore(string folder)
{
    public const string Pricing = "pricing.smolt";
    public const string Approval = "approval.smolt";
    public const string Events = "events.smolt";

    /// <summary>The scripts the host runs; the rest are helpers for them to import.</summary>
    public static readonly IReadOnlyList<string> HostFiles = [Pricing, Approval, Events];

    // The locator scripts import through: the importing file's folder and its 'modules' folder
    // only, never the user's modules folder or SMOLT_PATH.
    private static readonly ModuleLocator Locator = new(null, []);

    public string FolderOf(Shop shop) => Path.GetFullPath(Path.Combine(folder, shop.Id));

    /// <summary>The shop's rules files, as paths relative to its folder with '/' between parts.</summary>
    public IReadOnlyList<string> Files(Shop shop)
    {
        string root = FolderOf(shop);
        return Directory.Exists(root)
            ?
            [
                .. Directory
                    .GetFiles(root, "*.smolt", SearchOption.AllDirectories)
                    .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
                    .Order(StringComparer.Ordinal),
            ]
            : [];
    }

    /// <summary>The full path of a rules file, or null if the name would leave the shop's folder or isn't a script.</summary>
    public string? PathOf(Shop shop, string file)
    {
        // Folders and names of letters, digits, '-' and '_' only: no "..", no encoded separators.
        if (!FileName().IsMatch(file))
            return null;

        string path = Path.GetFullPath(Path.Combine(FolderOf(shop), file));
        return IsInside(shop, path) ? path : null;
    }

    /// <summary>The text of a rules file; null if there's no such file.</summary>
    public string? Read(Shop shop, string file) =>
        PathOf(shop, file) is { } path && File.Exists(path) ? File.ReadAllText(path) : null;

    public void Write(Shop shop, string file, string source)
    {
        string path = PathOf(shop, file)
            ?? throw new ArgumentException(
                $"'{file}' isn't a rules file of {shop.Id}.",
                nameof(file)
            );
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, source);
    }

    /// <summary>
    /// Saves the shop's smolt-host.json (<see cref="ShopRules.Scripting.ShopScripts.Describe"/>),
    /// which editors read for the names the service gives its scripts; only when it has changed
    /// (line endings aside, as a checkout on Windows may have turned them into CRLF).
    /// </summary>
    public void WriteHostDescription(Shop shop, string description)
    {
        string path = Path.Combine(FolderOf(shop), HostDescription.FileName);
        if (
            !File.Exists(path)
            || File.ReadAllText(path).ReplaceLineEndings("\n")
                != description.ReplaceLineEndings("\n")
        )
        {
            Directory.CreateDirectory(FolderOf(shop));
            File.WriteAllText(path, description);
        }
    }

    /// <summary>The full paths of the scripts a rules file imports, where <paramref name="sources"/> has them.</summary>
    public static IEnumerable<string> ImportsOf(
        string path,
        string source,
        Func<string, string?> sources
    ) =>
        SmoltLang
            .Analyze(source)
            .Statements.OfType<ImportStmt>()
            .Where(i => i.DotNet == null)
            .Select(i =>
                i.Path.Literal?.AsString() is { } written
                    ? Locator.Find(written, Path.GetDirectoryName(path), found =>
                        sources(found) != null
                    )
                    : null
            )
            .OfType<string>();

    [GeneratedRegex(@"^([A-Za-z0-9_-]+/)*[A-Za-z0-9_-]+\.smolt$")]
    private static partial Regex FileName();

    private bool IsInside(Shop shop, string path) =>
        path.StartsWith(
            FolderOf(shop) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase
        );
}
