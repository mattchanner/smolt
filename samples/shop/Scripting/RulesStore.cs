using System.Text.RegularExpressions;
using Smolt;
using Smolt.Ast;
using Smolt.Runtime;

namespace ShopRules.Scripting;

/// <summary>
/// Each shop's rules files, in a folder of their own under data/rules: pricing.smolt,
/// approval.smolt, events.smolt and any helpers (lib/*.smolt) those import. Imports are read
/// from disk when a script runs, which is why the rules live in files rather than only in memory.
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
            ? [.. Directory.GetFiles(root, "*.smolt", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
                .Order(StringComparer.Ordinal)]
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
        string path = PathOf(shop, file) ?? throw new ArgumentException($"'{file}' isn't a rules file of {shop.Id}.", nameof(file));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, source);
    }

    /// <summary>
    /// Copies the shop's rules to a folder of their own with one file changed, so a new version can
    /// be checked as the shop would be with it (its own tests, and those of the files importing it)
    /// before it replaces the live one. The folder is the same for each check of a shop, so callers
    /// check one at a time per shop; it is emptied first.
    /// </summary>
    /// <returns>The staged folder, laid out as the shop's.</returns>
    public string Stage(Shop shop, string file, string source)
    {
        string staged = Path.GetFullPath(Path.Combine(folder, "..", "checks", shop.Id));
        if (Directory.Exists(staged))
            Directory.Delete(staged, recursive: true);

        foreach (string existing in Files(shop))
        {
            string target = Path.Combine(staged, existing);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(PathOf(shop, existing)!, target);
        }

        _ = PathOf(shop, file) ?? throw new ArgumentException($"'{file}' isn't a rules file of {shop.Id}.", nameof(file));
        string changed = Path.Combine(staged, file);
        Directory.CreateDirectory(Path.GetDirectoryName(changed)!);
        File.WriteAllText(changed, source);
        return staged;
    }

    /// <summary>The full paths of the scripts a rules file imports, where they can be found.</summary>
    public static IEnumerable<string> ImportsOf(string path, string source) =>
        SmoltLang.Analyze(source).Statements.OfType<ImportStmt>()
            .Where(i => i.DotNet == null)
            .Select(i => i.Path.Literal?.AsString() is { } written ? Locator.Find(written, Path.GetDirectoryName(path)) : null)
            .OfType<string>();

    /// <summary>
    /// The imports in a rules file that would reach outside the shop's folder, such as
    /// import "../other-shop/pricing.smolt". ImportPolicy.Scripts stops assemblies and .NET
    /// namespaces but not paths, so the host checks every file before running any.
    /// </summary>
    public IEnumerable<Diagnostic> ImportsOutside(Shop shop, string file, string source)
    {
        string path = PathOf(shop, file) ?? throw new ArgumentException($"'{file}' isn't a rules file of {shop.Id}.", nameof(file));
        foreach (ImportStmt import in SmoltLang.Analyze(source).Statements.OfType<ImportStmt>())
        {
            if (import.DotNet != null || import.Path.Literal?.AsString() is not { } written)
                continue;

            string? target = Locator.Find(written, Path.GetDirectoryName(path));
            if (target != null && !IsInside(shop, target))
            {
                yield return new Diagnostic(DiagnosticKind.Semantic, import.Path.Line, import.Path.Column, import.Path.Lexeme.Length,
                    $"'{written}' is outside the shop's rules; a rules file can only import the shop's own files.");
            }
        }
    }

    [GeneratedRegex(@"^([A-Za-z0-9_-]+/)*[A-Za-z0-9_-]+\.smolt$")]
    private static partial Regex FileName();

    private bool IsInside(Shop shop, string path) =>
        path.StartsWith(FolderOf(shop) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
