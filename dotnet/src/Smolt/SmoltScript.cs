using System.Collections.Concurrent;

using Smolt.Ast;

namespace Smolt;

/// <summary>
/// A script scanned, parsed and resolved once by <see cref="SmoltLang.Compile(string, string?)"/>, ready to run
/// any number of times, in any <see cref="SmoltLang"/>, on any thread. It never changes after
/// compiling, so one can be shared freely; everything a run changes (globals, imported modules,
/// limits) belongs to the SmoltLang that runs it.
/// </summary>
public sealed class SmoltScript
{
    /// <param name="path">The full path of the file it was read from, which its errors name; null for none.</param>
    internal SmoltScript(string source, AnalysisResult analysis, string? path = null)
    {
        Source = source;
        Path = path;
        Diagnostics = path == null ? analysis.Diagnostics : analysis.Diagnostics.Select(d => d with { File = path }).ToList();
        Statements = analysis.Statements;
        GlobalCount = analysis.GlobalCount;
    }

    /// <summary>The source text it was compiled from.</summary>
    public string Source { get; }

    /// <summary>
    /// The full path given to <see cref="SmoltLang.Compile(string, string?)"/>: its errors name the
    /// file, and its imports are found from the file's folder. Null when compiled without one.
    /// </summary>
    public string? Path { get; }

    /// <summary>
    /// Its syntax and scope errors, and warnings: a script with any errors doesn't run, and
    /// running it reports them; warnings are reported and the script runs.
    /// </summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>Whether it has errors, not counting warnings.</summary>
    public bool HasErrors => Diagnostics.Any(d => !d.IsWarning);

    internal List<Stmt> Statements { get; }

    /// <summary>How many global names it uses, numbered by the Resolver: the cells a run binds them to.</summary>
    internal int GlobalCount { get; }

    // Imported files compiled once per text, by full path: each run reads the file again and
    // reuses the compiled script when the text hasn't changed.
    private static readonly ConcurrentDictionary<string, SmoltScript> Imports = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>An imported file's compiled script, compiled again only when its text has changed.</summary>
    internal static SmoltScript ForImport(string path, string source)
    {
        if (Imports.TryGetValue(path, out SmoltScript? cached) && cached.Source == source)
            return cached;

        SmoltScript script = new(source, SmoltLang.AnalyzeForRun(source, path));
        Imports[path] = script;
        return script;
    }
}
