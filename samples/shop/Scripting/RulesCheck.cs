using System.Collections.Concurrent;
using Smolt;
using Smolt.Runtime;
using Smolt.Tooling;

namespace ShopRules.Scripting;

/// <summary>A problem a check found, at a place in one of the shop's rules files.</summary>
/// <param name="File">The rules file, relative to the shop's folder, such as "lib/loyalty.smolt".</param>
/// <param name="Line">1-based; 0 when the problem isn't at any one place.</param>
/// <param name="Column">1-based, in UTF-16 units as JavaScript counts; 0 when unknown.</param>
/// <param name="Length">How much of the line it covers; 0 when unknown.</param>
/// <param name="Severity">"error", which stops the change going live, or "warning", which doesn't.</param>
public sealed record CheckProblem(
    string File,
    int Line,
    int Column,
    int Length,
    string Message,
    string Severity
)
{
    public bool IsError => Severity == "error";
}

/// <summary>One of a rules file's own tests, as the check ran it.</summary>
public sealed record CheckedTest(string File, string Name, bool Passed, double Milliseconds);

/// <summary>What checking a new version of a rules file found.</summary>
/// <param name="Accepted">Whether it is live: a PUT that passed. Always false for a check alone.</param>
public sealed record CheckResult(
    bool Passed,
    bool Accepted,
    IReadOnlyList<CheckProblem> Problems,
    IReadOnlyList<CheckedTest> Tests
);

/// <summary>
/// Checks a new version of a shop's rules file before it goes live, and makes it live only if it
/// passes. The file is checked as the shop would be with it: its problems in the editor for the
/// shop's real setup, that it defines what the host calls, that it imports nothing outside the
/// shop, and that its own tests pass, run as the host runs the file. A helper other files import
/// brings those files' checks and tests along, since a change to it can break them.
/// </summary>
public sealed class RulesCheck(RulesStore rules, ShopScripts scripts)
{
    /// <summary>What the host calls in each file, and with how many arguments.</summary>
    private static readonly Dictionary<string, (string Function, string Call)> Contracts = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        [RulesStore.Pricing] = ("discount", "discount(order)"),
        [RulesStore.Approval] = ("approve", "approve(order)"),
    };

    // A PUT's check and the change going live must not interleave with another PUT's. Checks
    // alone write nothing, so they run at once.
    private readonly ConcurrentDictionary<string, SemaphoreSlim> gates = new(
        StringComparer.OrdinalIgnoreCase
    );

    /// <summary>Checks a new version and, if it passes, makes it live; otherwise the old one keeps running.</summary>
    public async Task<CheckResult> AcceptAsync(
        Shop shop,
        string file,
        string source,
        CancellationToken cancellationToken
    )
    {
        SemaphoreSlim gate = gates.GetOrAdd(shop.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            CheckResult result = await CheckAsync(shop, file, source, cancellationToken);
            if (!result.Passed)
                return result;

            scripts.Replace(shop, file, source);
            return result with { Accepted = true };
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Checks a new version without saving it, for the editor's problems as you type.</summary>
    public async Task<CheckResult> CheckAsync(
        Shop shop,
        string file,
        string source,
        CancellationToken cancellationToken
    )
    {
        // The shop's files as they would be with the draft saved: imports of the changed file,
        // by the check's tooling and its tests alike, read the draft. Nothing is written.
        string root = rules.FolderOf(shop);
        string path = rules.PathOf(shop, file)
            ?? throw new ArgumentException(
                $"'{file}' isn't a rules file of {shop.Id}.",
                nameof(file)
            );
        Func<string, string?> sources = ScriptSources.Overlay([new(path, source)]);

        // Tests run against a copy of the shop, so one that places an order or sends a message
        // doesn't touch the real shop, and events.smolt's tests don't subscribe to its orders.
        Shop copy = shop.Copy();
        List<CheckProblem> problems = [];
        List<CheckedTest> tests = [];
        foreach (string checking in Affected(shop, path, sources))
            await CheckFileAsync(copy, root, checking, sources, problems, tests, cancellationToken);

        return new CheckResult(!problems.Any(p => p.IsError), false, problems, tests);
    }

    /// <summary>The changed file, then every one of the shop's files that imports it, directly or not.</summary>
    private List<string> Affected(Shop shop, string changed, Func<string, string?> sources)
    {
        Dictionary<string, string[]> imports = rules
            .Files(shop)
            .Select(file => rules.PathOf(shop, file)!)
            .ToDictionary(
                path => path,
                path => RulesStore.ImportsOf(path, sources(path) ?? "", sources).ToArray(),
                StringComparer.OrdinalIgnoreCase
            );

        List<string> affected = [changed];
        for (bool more = true; more; )
        {
            more = false;
            foreach ((string path, string[] targets) in imports)
            {
                if (
                    !affected.Contains(path, StringComparer.OrdinalIgnoreCase)
                    && targets.Any(t => affected.Contains(t, StringComparer.OrdinalIgnoreCase))
                )
                {
                    affected.Add(path);
                    more = true;
                }
            }
        }

        return affected;
    }

    private async Task CheckFileAsync(
        Shop copy,
        string root,
        string path,
        Func<string, string?> sources,
        List<CheckProblem> problems,
        List<CheckedTest> tests,
        CancellationToken cancellationToken
    )
    {
        string file = Relative(root, path);
        string source = sources(path) ?? "";
        string folder = Path.GetDirectoryName(path)!;
        int before = problems.Count;

        // The problems the editor shows, for the shop's real setup: syntax, scope, names that aren't
        // declared, imports that can't be found or leave the shop's folder, and values that don't
        // fit a hint (warnings).
        SmoltLang setUp = new(TextWriter.Null, TextWriter.Null);
        scripts.Prepare(setUp, copy, folder, root);
        setUp.Sources = sources;
        LanguageService tooling = setUp.LanguageServiceFor(source, path);
        problems.AddRange(
            tooling
                .Analysis.Diagnostics.Concat(tooling.GetImportDiagnostics())
                .Concat(tooling.GetNameDiagnostics())
                .Select(d => Problem(root, file, d))
        );

        if (
            Contracts.TryGetValue(file, out var contract)
            && Missing(tooling.Analysis, contract.Function) is { } missing
        )
            problems.Add(
                new CheckProblem(
                    file,
                    missing.Line,
                    missing.Column,
                    missing.Length,
                    $"The service calls {contract.Call}: {missing.Message}",
                    "error"
                )
            );

        // The file's own tests, each in a fresh SmoltLang set up as the host sets one up, only when
        // the file is otherwise sound: a test of a file that can't run would only repeat its problems.
        if (problems.Skip(before).Any(p => p.IsError))
            return;

        TestOptions options = new()
        {
            Imports = ImportPolicy.Scripts,
            Sources = sources,
            Prepare = smolt => scripts.Prepare(smolt, copy, folder, root),
        };
        TestResults results = await TestRunner.RunAsync(source, folder, options, cancellationToken);
        foreach (TestOutcome test in results.Tests)
        {
            tests.Add(
                new CheckedTest(file, test.Name, test.Passed, test.Duration.TotalMilliseconds)
            );
            if (test.Error is { } error)
                problems.Add(
                    Problem(root, file, error) with
                    {
                        Message = $"{test.Name} failed: {error.Message}",
                    }
                );
        }
    }

    /// <summary>Why the file doesn't define a function the host can call with one argument, or null if it does.</summary>
    private static (int Line, int Column, int Length, string Message)? Missing(
        AnalysisResult analysis,
        string function
    ) =>
        analysis.Functions.FirstOrDefault(f => f.Name == function) switch
        {
            null => (1, 1, 0, $"there's no top-level fun {function}."),
            { } found when found.Accepts(1) => null,
            { } found => (
                found.Line,
                found.Column,
                function.Length,
                $"{function} takes {found.Parameters.Count} parameters."
            ),
        };

    private static CheckProblem Problem(string root, string file, Diagnostic d) =>
        new(
            d.File is { } other ? Relative(root, other) : file,
            d.Line,
            d.Column,
            d.Length,
            d.Message,
            d.IsWarning ? "warning" : "error"
        );

    private static string Relative(string root, string path) =>
        Path.GetRelativePath(root, path).Replace('\\', '/');
}
