using Smolt.Ast;

namespace Smolt;

/// <summary>
/// "smolt test file.smolt": calls each global function whose name starts with "test" and that
/// takes no arguments, in the order they are declared. Each runs in a fresh copy of the file's
/// globals: the file is run again before every test. A test passes when it ends without an error.
/// </summary>
public static class TestRunner
{
    /// <returns>The exit code: 0 when every test passed, 1 when any failed, 65 when the file doesn't compile.</returns>
    public static int Run(string path, TextWriter output, TextWriter errors)
    {
        string source = File.ReadAllText(path);
        AnalysisResult analysis = SmoltLang.Analyze(source, path);
        if (analysis.HasErrors)
        {
            foreach (Diagnostic diagnostic in analysis.Diagnostics)
                errors.WriteLine(diagnostic);
            return 65;
        }

        List<string> tests = analysis.Statements
            .OfType<FunctionStmt>()
            .Where(f => f.Name.Lexeme.StartsWith("test", StringComparison.Ordinal) && f.Parameters.Count == 0 && !f.HasRest)
            .Select(f => f.Name.Lexeme)
            .ToList();

        if (tests.Count == 0)
        {
            output.WriteLine($"No tests in {Path.GetFileName(path)}: a test is a function whose name starts with 'test' and that takes no arguments.");
            return 0;
        }

        int failed = 0;
        foreach (string test in tests)
        {
            // Output and errors are kept, and shown only for a test that fails.
            StringWriter captured = new();
            SmoltLang smolt = new(captured, captured) { BaseDirectory = Path.GetDirectoryName(Path.GetFullPath(path)) };
            smolt.Run(source);
            if (!smolt.HasRuntimeError)
                smolt.Run($"{test}()");

            if (!smolt.HasRuntimeError)
            {
                output.WriteLine($"ok      {test}");
                continue;
            }

            failed++;
            output.WriteLine($"FAILED  {test}");
            foreach (string line in captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries))
                output.WriteLine($"        {line.TrimEnd('\r')}");
        }

        int passed = tests.Count - failed;
        output.WriteLine();
        output.WriteLine(failed == 0 ? $"{passed} passed" : $"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
