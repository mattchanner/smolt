using System.Collections.Concurrent;
using Smolt;
using Smolt.Ast;
using Smolt.Parser;
using Smolt.Runtime;
using Smolt.Tooling;

namespace ShopRules.Scripting;

/// <summary>A problem a check found, at a place in one of the shop's rules files.</summary>
/// <param name="File">The rules file, relative to the shop's folder, such as "lib/loyalty.smolt".</param>
/// <param name="Line">1-based; 0 when the problem isn't at any one place.</param>
/// <param name="Column">1-based, in UTF-16 units as JavaScript counts; 0 when unknown.</param>
/// <param name="Length">How much of the line it covers; 0 when unknown.</param>
/// <param name="Severity">"error", which stops the change going live, or "warning", which doesn't.</param>
public sealed record CheckProblem(string File, int Line, int Column, int Length, string Message, string Severity)
{
    public bool IsError => Severity == "error";
}

/// <summary>One of a rules file's own tests, as the check ran it.</summary>
public sealed record CheckedTest(string File, string Name, bool Passed, double Milliseconds);

/// <summary>What checking a new version of a rules file found.</summary>
/// <param name="Accepted">Whether it is live: a PUT that passed. Always false for a check alone.</param>
public sealed record CheckResult(bool Passed, bool Accepted, IReadOnlyList<CheckProblem> Problems, IReadOnlyList<CheckedTest> Tests);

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
    private static readonly Dictionary<string, (string Function, string Call)> Contracts = new(StringComparer.OrdinalIgnoreCase)
    {
        [RulesStore.Pricing] = ("discount", "discount(order)"),
        [RulesStore.Approval] = ("approve", "approve(order)"),
    };

    // One check at a time per shop: a check stages the shop's files in a folder of its own, and a
    // PUT's check and the change going live must not interleave with another PUT's.
    private readonly ConcurrentDictionary<string, SemaphoreSlim> gates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Checks a new version without saving it, for the editor's problems as you type.</summary>
    public async Task<CheckResult> CheckAsync(Shop shop, string file, string source, CancellationToken cancellationToken)
    {
        SemaphoreSlim gate = GateOf(shop);
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await CheckStagedAsync(shop, file, source, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Checks a new version and, if it passes, makes it live; otherwise the old one keeps running.</summary>
    public async Task<CheckResult> AcceptAsync(Shop shop, string file, string source, CancellationToken cancellationToken)
    {
        SemaphoreSlim gate = GateOf(shop);
        await gate.WaitAsync(cancellationToken);
        try
        {
            CheckResult result = await CheckStagedAsync(shop, file, source, cancellationToken);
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

    private SemaphoreSlim GateOf(Shop shop) => gates.GetOrAdd(shop.Id, _ => new SemaphoreSlim(1, 1));

    private async Task<CheckResult> CheckStagedAsync(Shop shop, string file, string source, CancellationToken cancellationToken)
    {
        string staged = rules.Stage(shop, file, source);

        // Tests run against a copy of the shop, so one that places an order or sends a message
        // doesn't touch the real shop, and events.smolt's tests don't subscribe to its orders.
        Shop copy = shop.Copy();
        List<CheckProblem> problems = [];
        List<CheckedTest> tests = [];
        foreach (string checking in Affected(staged, file))
            await CheckFileAsync(shop, copy, staged, checking, problems, tests, cancellationToken);

        return new CheckResult(!problems.Any(p => p.IsError), false, problems, tests);
    }

    /// <summary>The changed file, then every staged file that imports it, directly or not.</summary>
    private static List<string> Affected(string staged, string file)
    {
        Dictionary<string, string[]> imports = Directory.GetFiles(staged, "*.smolt", SearchOption.AllDirectories)
            .ToDictionary(path => path, path => RulesStore.ImportsOf(path, File.ReadAllText(path)).ToArray(), StringComparer.OrdinalIgnoreCase);

        List<string> affected = [Path.GetFullPath(Path.Combine(staged, file))];
        for (bool more = true; more;)
        {
            more = false;
            foreach ((string path, string[] targets) in imports)
            {
                if (!affected.Contains(path, StringComparer.OrdinalIgnoreCase) && targets.Any(t => affected.Contains(t, StringComparer.OrdinalIgnoreCase)))
                {
                    affected.Add(path);
                    more = true;
                }
            }
        }

        return [.. affected.Select(path => Relative(staged, path))];
    }

    private async Task CheckFileAsync(Shop shop, Shop copy, string staged, string file, List<CheckProblem> problems, List<CheckedTest> tests,
        CancellationToken cancellationToken)
    {
        string path = Path.Combine(staged, file);
        string source = await File.ReadAllTextAsync(path, cancellationToken);
        int before = problems.Count;

        // Imports must stay in the shop's folder. (ImportPolicy.Scripts refuses assemblies, not paths.)
        problems.AddRange(rules.ImportsOutside(shop, file, source).Select(d => Problem(staged, file, d)));

        // The problems the editor shows, for the shop's real setup: syntax, scope, names that aren't
        // declared, imports that can't be found, and values that don't fit a hint (warnings).
        SmoltLang setUp = new(TextWriter.Null, TextWriter.Null);
        scripts.Prepare(setUp, copy, Path.GetDirectoryName(path)!);
        LanguageService tooling = setUp.LanguageServiceFor(source, path);
        problems.AddRange(tooling.Analysis.Diagnostics
            .Concat(tooling.GetImportDiagnostics())
            .Concat(tooling.GetNameDiagnostics())
            .Select(d => Problem(staged, file, d)));

        if (Contracts.TryGetValue(file, out var contract) && Missing(tooling.Analysis, contract.Function) is { } missing)
            problems.Add(new CheckProblem(file, missing.Line, missing.Column, missing.Length, $"The service calls {contract.Call}: {missing.Message}", "error"));

        // The file's own tests, each in a fresh SmoltLang set up as the host sets one up, only when
        // the file is otherwise sound: a test of a file that can't run would only repeat its problems.
        if (problems.Skip(before).Any(p => p.IsError))
            return;

        TestOptions options = new()
        {
            Imports = ImportPolicy.Scripts,
            Prepare = smolt => scripts.Prepare(smolt, copy, Path.GetDirectoryName(path)!),
        };
        TestResults results = await TestRunner.RunAsync(source, Path.GetDirectoryName(path), options, cancellationToken);
        Dictionary<string, Token> names = TestRunner.Find(tooling.Analysis).DistinctBy(f => f.Name.Lexeme).ToDictionary(f => f.Name.Lexeme, f => f.Name);
        foreach (TestOutcome test in results.Tests)
        {
            tests.Add(new CheckedTest(file, test.Name, test.Passed, test.Duration.TotalMilliseconds));
            if (test.Error is not { } error)
                continue;

            // A limit's error has no line; put it on the test's name.
            Token name = names[test.Name];
            CheckProblem problem = error.Line > 0
                ? Problem(staged, file, error)
                : new CheckProblem(file, name.Line, name.Column, name.Lexeme.Length, error.Message, "error");
            problems.Add(problem with { Message = $"{test.Name} failed: {error.Message}" });
        }
    }

    /// <summary>Why the file doesn't define a function the host can call with one argument, or null if it does.</summary>
    private static (int Line, int Column, int Length, string Message)? Missing(AnalysisResult analysis, string function)
    {
        IFunctionNode? found = null;
        Token? name = null;
        foreach (Stmt statement in analysis.Statements)
        {
            (found, name) = statement switch
            {
                FunctionStmt f when f.Name.Lexeme == function => (f, f.Name),
                VarStmt { Initializer: LambdaExpression lambda } v when v.Name.Lexeme == function => (lambda, v.Name),
                _ => (found, name),
            };
        }

        if (found == null || name == null)
            return (1, 1, 0, $"there's no top-level fun {function}.");

        int required = found.Defaults.Count(d => d == null) - (found.HasRest ? 1 : 0);
        bool fits = required <= 1 && (found.HasRest || found.Parameters.Count >= 1);
        return fits ? null : (name.Line, name.Column, name.Lexeme.Length, $"{function} takes {found.Parameters.Count} parameters.");
    }

    private static CheckProblem Problem(string staged, string file, Diagnostic d) => new(
        d.File is { } other ? Relative(staged, other) : file,
        d.Line, d.Column, d.Length, d.Message, d.IsWarning ? "warning" : "error");

    private static string Relative(string staged, string path) =>
        Path.GetRelativePath(staged, path).Replace('\\', '/');
}
