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
        Diagnostics =
            path == null
                ? analysis.Diagnostics
                : analysis.Diagnostics.Select(d => d with { File = path }).ToList();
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

    /// <summary>
    /// The functions it declares at its top level, with "fun" or as a "let" holding a lambda, in
    /// the order they are declared, so a host can check it defines what the host will call (and
    /// with which parameters) before running it.
    /// </summary>
    public IReadOnlyList<ScriptFunction> Functions => functions ??= ScriptFunction.Of(Statements);

    private IReadOnlyList<ScriptFunction>? functions;

    /// <summary>How many global names it uses, numbered by the Resolver: the cells a run binds them to.</summary>
    internal int GlobalCount { get; }

    // Imported files compiled once per text, by full path: each run reads the file again and
    // reuses the compiled script when the text hasn't changed. A few texts are kept for each path,
    // newest first, so runs that read one file differently (a host's draft through
    // SmoltLang.Sources, and the file on disk) each find their own without compiling again.
    private static readonly ConcurrentDictionary<string, SmoltScript[]> Imports = new(
        StringComparer.OrdinalIgnoreCase
    );

    /// <summary>How many texts of one path <see cref="ForImport"/> keeps compiled.</summary>
    internal const int TextsKept = 4;

    /// <summary>An imported file's compiled script, compiled again only when its text is new.</summary>
    internal static SmoltScript ForImport(string path, string source)
    {
        if (
            Imports.TryGetValue(path, out SmoltScript[]? cached)
            && Array.Find(cached, s => s.Source == source) is { } found
        )
            return found;

        SmoltScript script = new(source, SmoltLang.AnalyzeForRun(source, path));
        Imports.AddOrUpdate(path, [script], (_, kept) =>
            [script, .. kept.Where(s => s.Source != source).Take(TextsKept - 1)]
        );
        return script;
    }

    /// <summary>The texts of a path compiled and kept, newest first; for tests.</summary>
    internal static IEnumerable<string> KeptTexts(string path) =>
        Imports.TryGetValue(path, out SmoltScript[]? cached) ? cached.Select(s => s.Source) : [];
}
