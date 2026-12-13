using System.Text.Json.Nodes;
using Smolt.Ast;
using Smolt.Runtime;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Smolt;

/// <summary>What <c>smolt test</c> and <see cref="TestRunner.RunAsync"/> run, how each test is set up, and how <c>smolt test</c> reports.</summary>
public sealed record TestOptions
{
    /// <summary>The tests to run, by name; empty for all of them. They run in the file's order.</summary>
    public IReadOnlyCollection<string> Only { get; init; } = [];

    /// <summary>Report one JSON object a line, for editors, instead of text for people.</summary>
    public bool Json { get; init; }

    /// <summary>What the script may import; the command line allows .NET namespaces.</summary>
    public ImportPolicy Imports { get; init; } = ImportPolicy.All;

    /// <summary>
    /// Called with each test's fresh <see cref="SmoltLang"/> before the script runs, after
    /// <see cref="Imports"/> is applied: where a host adds its types, modules and globals and
    /// sets its limits, as it does for a real run.
    /// </summary>
    public Action<SmoltLang>? Prepare { get; init; }

    /// <summary>
    /// Reads the scripts the script imports (<see cref="SmoltLang.Sources"/>), so its tests can
    /// run against drafts that aren't saved; from disk when null. Applied before <see cref="Prepare"/>.
    /// </summary>
    public Func<string, string?>? Sources { get; init; }
}

/// <summary>How one test went.</summary>
/// <param name="Error">The error that failed it; null when it passed.</param>
public sealed record TestOutcome(string Name, Diagnostic? Error, TimeSpan Duration)
{
    public bool Passed => Error == null;

    /// <summary>
    /// What the test printed, the run of the script before it included; empty from
    /// <see cref="TestRunner.RunTestAsync"/>, which writes it to the writer it is given.
    /// </summary>
    public string Output { get; init; } = "";
}

/// <summary>What <see cref="TestRunner.RunAsync"/> found.</summary>
/// <param name="Diagnostics">The script's syntax and scope errors, and its warnings; no test runs when there is an error.</param>
/// <param name="Tests">How each test went, in the script's order.</param>
public sealed record TestResults(
    IReadOnlyList<Diagnostic> Diagnostics,
    IReadOnlyList<TestOutcome> Tests
)
{
    /// <summary>True when the script compiled and every test passed (and so when it has no tests).</summary>
    public bool Passed => !Diagnostics.Any(d => !d.IsWarning) && Tests.All(t => t.Passed);
}

/// <summary>
/// "smolt test file.smolt": calls each global function whose name starts with "test" and that
/// takes no arguments, in the order they are declared. Each runs in a fresh copy of the file's
/// globals: the file is run again before every test. A test passes when it ends without an error.
/// </summary>
public static class TestRunner
{
    /// <summary>The usage error exit code, as the command line gives for a script it can't run.</summary>
    public const int UsageError = 64;

    /// <summary>The file's tests: its top-level functions named test... that take no arguments, in order.</summary>
    public static IReadOnlyList<FunctionStmt> Find(AnalysisResult analysis) =>
        analysis
            .Statements.OfType<FunctionStmt>()
            .Where(f =>
                f.Name.Lexeme.StartsWith("test", StringComparison.Ordinal)
                && f.Parameters.Count == 0
                && !f.HasRest
            )
            .ToList();

    /// <returns>
    /// The exit code: 0 when every test passed, 1 when any failed, 64 when a test asked for isn't
    /// there, 65 when the file doesn't compile.
    /// </returns>
    /// <remarks>
    /// With <see cref="TestOptions.Json"/>, each line of output is an object whose "event" is
    /// "error" (a compile error, with "message", "line", "column"), "started" ("test"), "passed"
    /// ("test", "duration" in milliseconds, "output") or "failed" (those, and the error's
    /// "message", "line", "column" and "file", null for the script itself).
    /// </remarks>
    public static int Run(
        string path,
        TextWriter output,
        TextWriter errors,
        TestOptions? options = null
    )
    {
        options ??= new TestOptions();
        string source = File.ReadAllText(path);
        AnalysisResult analysis = SmoltLang.Analyze(source, path);
        if (analysis.HasErrors)
        {
            foreach (Diagnostic diagnostic in analysis.Diagnostics)
            {
                if (options.Json)
                    output.WriteLine(Event("error", null, diagnostic).ToJsonString());
                else
                    errors.WriteLine(diagnostic);
            }
            return 65;
        }

        List<string> tests = Selected(analysis, options.Only, out string? missing);
        if (missing != null)
        {
            errors.WriteLine($"{Path.GetFileName(path)} has no test named '{missing}'.");
            return UsageError;
        }

        if (tests.Count == 0)
        {
            if (!options.Json)
                output.WriteLine(
                    $"No tests in {Path.GetFileName(path)}: a test is a function whose name starts with 'test' and that takes no arguments."
                );
            return 0;
        }

        int failed = 0;
        foreach (string test in tests)
        {
            if (options.Json)
                output.WriteLine(
                    new JsonObject { ["event"] = "started", ["test"] = test }.ToJsonString()
                );

            // Output and errors are kept, and shown only for a test that fails.
            TestOutcome outcome = RunCapturedAsync(
                    source,
                    BaseDirectoryOf(path),
                    test,
                    options,
                    withErrors: !options.Json,
                    default
                )
                .GetAwaiter()
                .GetResult();
            if (!outcome.Passed)
                failed++;

            if (options.Json)
            {
                JsonObject report = Event(
                    outcome.Passed ? "passed" : "failed",
                    test,
                    outcome.Error
                );
                report["duration"] = outcome.Duration.TotalMilliseconds;
                report["output"] = outcome.Output;
                output.WriteLine(report.ToJsonString());
                continue;
            }

            output.WriteLine($"{(outcome.Passed ? "ok" : "FAILED"), -8}{test}");
            if (outcome.Passed)
                continue;

            foreach (
                string line in outcome.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            )
                output.WriteLine($"        {line.TrimEnd('\r')}");
        }

        if (!options.Json)
        {
            int passed = tests.Count - failed;
            output.WriteLine();
            output.WriteLine(
                failed == 0 ? $"{passed} passed" : $"{passed} passed, {failed} failed"
            );
        }

        return failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// Runs a script's tests from its source, for a host checking a script before it uses it:
    /// each test runs as <c>smolt test</c> runs it, in a fresh <see cref="SmoltLang"/> that
    /// <see cref="TestOptions.Prepare"/> sets up, after a fresh run of the script.
    /// </summary>
    /// <param name="baseDirectory">The folder imports and <c>File</c> paths are relative to; null for the current directory.</param>
    /// <param name="options">The tests to run and how to set each up; <see cref="TestOptions.Json"/> is ignored.</param>
    /// <exception cref="ArgumentException">A test named in <see cref="TestOptions.Only"/> isn't in the script.</exception>
    public static async Task<TestResults> RunAsync(
        string source,
        string? baseDirectory = null,
        TestOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        options ??= new TestOptions();
        AnalysisResult analysis = SmoltLang.Analyze(source);
        if (analysis.HasErrors)
            return new TestResults(analysis.Diagnostics, []);

        List<string> tests = Selected(analysis, options.Only, out string? missing);
        if (missing != null)
            throw new ArgumentException(
                $"The script has no test named '{missing}'.",
                nameof(options)
            );

        List<TestOutcome> outcomes = [];
        foreach (string test in tests)
            outcomes.Add(
                await RunCapturedAsync(
                    source,
                    baseDirectory,
                    test,
                    options,
                    withErrors: false,
                    cancellationToken
                )
            );
        return new TestResults(analysis.Diagnostics, outcomes);
    }

    /// <summary>
    /// Runs the file in a fresh <see cref="SmoltLang"/>, then calls one test, writing what they print
    /// and the error that ends them.
    /// </summary>
    /// <param name="prepare">Called with the <see cref="SmoltLang"/> before it runs, to attach a debugger, say.</param>
    public static Task<TestOutcome> RunTestAsync(
        string source,
        string path,
        string test,
        TextWriter output,
        TextWriter errors,
        Action<SmoltLang>? prepare = null,
        CancellationToken cancellationToken = default
    ) =>
        RunTestInAsync(
            source,
            BaseDirectoryOf(path),
            test,
            output,
            errors,
            prepare,
            cancellationToken
        );

    private static async Task<TestOutcome> RunTestInAsync(
        string source,
        string? baseDirectory,
        string test,
        TextWriter output,
        TextWriter errors,
        Action<SmoltLang>? prepare,
        CancellationToken cancellationToken
    )
    {
        Stopwatch clock = Stopwatch.StartNew();
        SmoltLang smolt = new(output, errors, TextReader.Null) { BaseDirectory = baseDirectory };
        prepare?.Invoke(smolt);

        await smolt.RunAsync(source, cancellationToken);
        Diagnostic? error = smolt.Diagnostics.LastOrDefault(d => !d.IsWarning);
        if (error == null)
        {
            try
            {
                await smolt.CallAsync(test, cancellationToken);
            }
            catch (ScriptException e)
            {
                foreach (Diagnostic diagnostic in e.Diagnostics)
                    errors.WriteLine(diagnostic);
                error = e.Diagnostics.LastOrDefault()
                    ?? new Diagnostic(DiagnosticKind.Runtime, 0, 0, 0, e.Message);
            }
        }

        output.Flush();
        errors.Flush();
        return new TestOutcome(test, error, clock.Elapsed);
    }

    /// <summary>
    /// Runs one test set up by <paramref name="options"/>, keeping what it prints in
    /// <see cref="TestOutcome.Output"/>, with the error's report too when <paramref name="withErrors"/>.
    /// </summary>
    private static async Task<TestOutcome> RunCapturedAsync(
        string source,
        string? baseDirectory,
        string test,
        TestOptions options,
        bool withErrors,
        CancellationToken cancellationToken
    )
    {
        StringWriter captured = new(),
            capturedErrors = new();
        TestOutcome outcome = await RunTestInAsync(
            source,
            baseDirectory,
            test,
            captured,
            withErrors ? captured : capturedErrors,
            smolt =>
            {
                smolt.Imports = options.Imports;
                smolt.Sources = options.Sources;
                options.Prepare?.Invoke(smolt);
            },
            cancellationToken
        );
        return outcome with { Output = captured.ToString() };
    }

    /// <summary>The tests to run, in the file's order: those named, or all of them when none are.</summary>
    /// <param name="missing">The first name asked for that the file has no test for.</param>
    private static List<string> Selected(
        AnalysisResult analysis,
        IReadOnlyCollection<string> only,
        out string? missing
    )
    {
        List<string> tests = Find(analysis).Select(f => f.Name.Lexeme).ToList();
        missing = only.FirstOrDefault(name => !tests.Contains(name));
        return only.Count == 0 ? tests : tests.Where(only.Contains).ToList();
    }

    private static string? BaseDirectoryOf(string path) =>
        Path.GetDirectoryName(Path.GetFullPath(path));

    private static JsonObject Event(string name, string? test, Diagnostic? error)
    {
        JsonObject report = new() { ["event"] = name };
        if (test != null)
            report["test"] = test;
        if (error != null)
        {
            report["message"] = error.Message;
            report["line"] = error.Line;
            report["column"] = error.Column;
            report["file"] = error.File;
        }
        return report;
    }
}
