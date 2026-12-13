using Stopwatch = System.Diagnostics.Stopwatch;
using System.Text.Json.Nodes;
using Smolt.Ast;
using Smolt.Runtime;

namespace Smolt;

/// <summary>What <c>smolt test</c> runs and how it reports.</summary>
public sealed record TestOptions
{
    /// <summary>The tests to run, by name; empty for all of them. They run in the file's order.</summary>
    public IReadOnlyCollection<string> Only { get; init; } = [];

    /// <summary>Report one JSON object a line, for editors, instead of text for people.</summary>
    public bool Json { get; init; }

    /// <summary>What the script may import; the command line allows .NET namespaces.</summary>
    public ImportPolicy Imports { get; init; } = ImportPolicy.All;
}

/// <summary>How one test went.</summary>
/// <param name="Error">The error that failed it; null when it passed.</param>
public sealed record TestOutcome(string Name, Diagnostic? Error, TimeSpan Duration)
{
    public bool Passed => Error == null;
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
    public static IReadOnlyList<FunctionStmt> Find(AnalysisResult analysis) => analysis.Statements
        .OfType<FunctionStmt>()
        .Where(f => f.Name.Lexeme.StartsWith("test", StringComparison.Ordinal) && f.Parameters.Count == 0 && !f.HasRest)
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
    public static int Run(string path, TextWriter output, TextWriter errors, TestOptions? options = null)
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

        List<string> tests = Find(analysis).Select(f => f.Name.Lexeme).ToList();
        if (options.Only.FirstOrDefault(name => !tests.Contains(name)) is { } missing)
        {
            errors.WriteLine($"{Path.GetFileName(path)} has no test named '{missing}'.");
            return UsageError;
        }

        if (options.Only.Count > 0)
            tests = tests.Where(options.Only.Contains).ToList();

        if (tests.Count == 0)
        {
            if (!options.Json)
                output.WriteLine($"No tests in {Path.GetFileName(path)}: a test is a function whose name starts with 'test' and that takes no arguments.");
            return 0;
        }

        int failed = 0;
        foreach (string test in tests)
        {
            if (options.Json)
                output.WriteLine(new JsonObject { ["event"] = "started", ["test"] = test }.ToJsonString());

            // Output and errors are kept, and shown only for a test that fails.
            StringWriter captured = new(), capturedErrors = new();
            TestOutcome outcome = RunTestAsync(source, path, test, captured, options.Json ? capturedErrors : captured,
                    smolt => smolt.Imports = options.Imports)
                .GetAwaiter().GetResult();
            if (!outcome.Passed)
                failed++;

            if (options.Json)
            {
                JsonObject report = Event(outcome.Passed ? "passed" : "failed", test, outcome.Error);
                report["duration"] = outcome.Duration.TotalMilliseconds;
                report["output"] = captured.ToString();
                output.WriteLine(report.ToJsonString());
                continue;
            }

            output.WriteLine($"{(outcome.Passed ? "ok" : "FAILED"),-8}{test}");
            if (outcome.Passed)
                continue;

            foreach (string line in captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries))
                output.WriteLine($"        {line.TrimEnd('\r')}");
        }

        if (!options.Json)
        {
            int passed = tests.Count - failed;
            output.WriteLine();
            output.WriteLine(failed == 0 ? $"{passed} passed" : $"{passed} passed, {failed} failed");
        }

        return failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// Runs the file in a fresh <see cref="SmoltLang"/>, then calls one test, writing what they print
    /// and the error that ends them.
    /// </summary>
    /// <param name="prepare">Called with the <see cref="SmoltLang"/> before it runs, to attach a debugger, say.</param>
    public static async Task<TestOutcome> RunTestAsync(string source, string path, string test, TextWriter output, TextWriter errors,
        Action<SmoltLang>? prepare = null, CancellationToken cancellationToken = default)
    {
        Stopwatch clock = Stopwatch.StartNew();
        SmoltLang smolt = new(output, errors, TextReader.Null) { BaseDirectory = Path.GetDirectoryName(Path.GetFullPath(path)) };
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
                error = e.Diagnostics.LastOrDefault() ?? new Diagnostic(DiagnosticKind.Runtime, 0, 0, 0, e.Message);
            }
        }

        output.Flush();
        errors.Flush();
        return new TestOutcome(test, error, clock.Elapsed);
    }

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
