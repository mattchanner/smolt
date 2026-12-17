using Smolt.Modules;
using Smolt.Runtime;

namespace Smolt.Tooling;

/// <summary>
/// The files a script imports, analysed for the editor so completion, hover and go to
/// definition can see into them. Each file is analysed again only when its text changes.
/// Shared by the language services of a script and the files it imports.
/// </summary>
/// <param name="readFile">Reads a file by full path; null when it can't be read. Reads from disk by default (<see cref="ScriptSources"/>).</param>
/// <param name="locator">Finds the files imports name; by default as scripts do when they run.</param>
/// <param name="natives">The built-ins the files can use; the standard ones by default.</param>
public sealed class ImportedFiles(
    Func<string, string?>? readFile = null,
    ModuleLocator? locator = null,
    IReadOnlyList<Builtin>? natives = null
)
{
    private readonly Func<string, string?> readFile = readFile ?? ScriptSources.FromDisk;

    /// <summary>Scripts the host gives by name, which imports find first; null for none.</summary>
    public HostScripts? Scripts { get; init; }

    private string? read(string path) => Scripts?.Read(path) ?? readFile(path);

    /// <summary>The built-ins the files can use, such as those a host adds; the standard ones by default.</summary>
    public IReadOnlyList<Builtin> Natives { get; } = natives ?? Builtins.All;

    public ModuleLocator Locator { get; } = locator ?? ModuleLocator.FromEnvironment();

    /// <summary>
    /// What the scripts may import, as the host running them allows; imports it refuses are
    /// reported as problems. Everything, .NET namespaces included, by default.
    /// </summary>
    public ImportPolicy Policy { get; init; } = ImportPolicy.DotNet;

    /// <summary>
    /// The full path of the file an import names, as <see cref="ModuleLocator.Find"/> finds it,
    /// but seeing scripts as this reads them, so one open in the editor and not yet saved counts.
    /// </summary>
    public string? Find(string written, string? scriptFolder) =>
        Scripts?.PathOf(written)
        ?? Locator.Find(written, scriptFolder, path =>
            ModuleLocator.IsAssembly(path) ? File.Exists(path) : read(path) != null
        );

    /// <summary>The module a .NET assembly offers, or the reason it can't be loaded.</summary>
    public (NativeType? Module, string? Problem) AssemblyModule(string path)
    {
        try
        {
            return (AssemblyModules.Load(path), null);
        }
        catch (Exception e) when (e is ScriptError or IOException or UnauthorizedAccessException)
        {
            return (null, e.Message);
        }
    }

    /// <summary>
    /// The .NET namespace an 'import dotnet' names, its types as members, or the reason it can't be
    /// imported. Namespaces are reflected once per process (<see cref="DotNetNamespaces"/>), so this is cheap.
    /// </summary>
    public (NativeType? Module, string? Problem) Namespace(string name) =>
        DotNetNamespaces.Find(name) is { } module
            ? (module, null)
            : (null, DotNetNamespaces.Problem(name));

    private readonly Dictionary<string, (string Text, LanguageService Service)> analysed = new(
        StringComparer.OrdinalIgnoreCase
    );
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

            LanguageService service = new(text, SmoltLang.Analyze(text, path), path, this, Natives);
            analysed[path] = (text, service);
            return service;
        }
    }
}
