using System.Reflection;
using System.Text;
using Smolt.Runtime;

namespace Smolt;

public static class Program
{
    /// <summary>Exit code for a command line that names no script that can be run.</summary>
    public const int UsageError = 64;

    public const string Usage = """
        Usage:
          smolt                      start the REPL
          smolt script.smolt [args]  run a script; it reads the arguments as Env.args
          smolt test [--json] script.smolt [test...]
                                     run the script's test functions, or those named;
                                     --json reports each as a line of JSON, for editors
          smolt fmt [--check] path   format scripts, or the .smolt files in a folder;
                                     --check lists those not formatted and changes nothing
          smolt lsp                  run the language server, for editors, over stdin and stdout
          smolt dap                  run the debug adapter, for editors, over stdin and stdout
          smolt --version            show the version
          smolt --help               show this message
        """;

    /// <summary>
    /// The version this command was built as: its informational version without the
    /// "+commit" the SDK appends.
    /// </summary>
    public static string Version
    {
        get
        {
            string version = typeof(Program)
                .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion
                ?? typeof(Program).Assembly.GetName().Version?.ToString(3)
                ?? "0.0.0";
            return version.Split('+')[0];
        }
    }

    public static int Main(string[] args)
    {
        if (args.Length == 0)
            return RunPrompt();

        if (args[0] is "-h" or "--help" or "/?")
        {
            Console.WriteLine(Usage);
            return 0;
        }

        if (args is ["--version" or "-v"])
        {
            Console.WriteLine($"smolt {Version}");
            return 0;
        }

        if (args[0] == "lsp" && args.Skip(1).All(a => a == "--stdio"))
            return RunLanguageServer();

        if (args is ["dap"])
            return RunDebugAdapter();

        if (args[0] == "fmt" && args.Length > 1)
            return FormatCommand.Run(args[1..], Console.Out, Console.Error);

        // "smolt test" and "smolt fmt" alone run a script named "test" or "fmt", if there is one.
        bool testing = args[0] == "test" && args.Length > 1;
        string[] testArguments = testing ? args[1..].Where(a => a != "--json").ToArray() : [];
        if (testing && testArguments.Length == 0)
        {
            Console.Error.WriteLine("Name the script whose tests to run.");
            Console.Error.WriteLine(Usage);
            return UsageError;
        }

        string script = testing ? testArguments[0] : args[0];
        if (!File.Exists(script))
        {
            Console.Error.WriteLine($"Can't find the script '{script}'.");
            Console.Error.WriteLine(Usage);
            return UsageError;
        }

        if (!testing)
            return RunFile(script, args[1..]);

        TestOptions options = new()
        {
            Only = testArguments[1..],
            Json = args[1..].Contains("--json"),
            Imports = ImportPolicy.DotNet,
            Prepare = smolt => smolt.Http = ScriptHttp.Unrestricted,
        };
        return TestRunner.Run(script, Console.Out, Console.Error, options);
    }

    /// <param name="arguments">The arguments after the script's name, which the script reads as Env.args.</param>
    private static int RunFile(string path, string[] arguments)
    {
        using Terminal terminal = new();
        string source = File.ReadAllText(path);
        // Buffer stdout: Console's own writer flushes on every line, which dominates
        // the run time of print-heavy scripts.
        using StreamWriter output = new(
            Console.OpenStandardOutput(),
            new UTF8Encoding(false),
            64 * 1024
        );
        SmoltLang smolt = new(output, Console.Error)
        {
            BaseDirectory = Path.GetDirectoryName(Path.GetFullPath(path)),
            Arguments = arguments,
            // Scripts run from the command line may use .NET namespaces and send any request:
            // the user runs them as programs.
            Imports = ImportPolicy.DotNet,
            Http = ScriptHttp.Unrestricted,
        };

        Styles styles = Styles.ForTerminal();
        if (terminal.ColorErrors)
            ColorErrors(smolt, styles, file => file == null ? source : ReadOrNull(file));
        if (terminal.ColorOutput)
            smolt.FormatHelp = line => styles.Help(line, LineEditor.Width());

        smolt.Run(source);
        output.Flush();

        if (smolt.Diagnostics.LastOrDefault(d => d.Kind == DiagnosticKind.Runtime) is { } error)
        {
            foreach (string line in StackTraceLines(error))
                Console.Error.WriteLine(terminal.ColorErrors ? styles.StackLine(line) : line);
        }

        if (smolt.HasError)
            return 65;
        if (smolt.HasRuntimeError)
            return 70;
        return smolt.ExitCode ?? 0;
    }

    /// <summary>
    /// What the command line prints under a runtime error: the calls in progress, innermost
    /// first, one a line, with a run of the same frame (deep recursion) shown once and counted.
    /// Nothing when the error happened at the top level, where its own line says it all.
    /// </summary>
    public static IEnumerable<string> StackTraceLines(Diagnostic error)
    {
        IReadOnlyList<ScriptStackFrame> trace = error.StackTrace;
        if (trace.Count < 2)
            yield break;

        // Each frame with how many times it came in a row; null for the frames left out of the middle.
        List<(ScriptStackFrame? Frame, int Count)> runs = [];
        for (int i = 0; i < trace.Count; i++)
        {
            if (i == 40 && error.OmittedFrames > 0)
                runs.Add((null, error.OmittedFrames));

            if (runs.Count > 0 && runs[^1].Frame == trace[i])
                runs[^1] = (trace[i], runs[^1].Count + 1);
            else
                runs.Add((trace[i], 1));
        }

        foreach ((ScriptStackFrame? frame, int count) in runs)
        {
            if (frame == null)
            {
                yield return $"  ... {count:N0} more calls";
                continue;
            }

            yield return $"  in {frame}";
            if (count > 1)
                yield return $"  ... {count - 1:N0} more time{(count == 2 ? "" : "s")}";
        }
    }

    private static int RunLanguageServer()
    {
        // Standard output carries the protocol, so anything else written there goes to errors.
        Stream input = Console.OpenStandardInput(),
            output = Console.OpenStandardOutput();
        Console.SetOut(Console.Error);
        return Smolt
            .LanguageServer.SmoltLanguageServer.RunAsync(input, output)
            .GetAwaiter()
            .GetResult();
    }

    private static int RunDebugAdapter()
    {
        // Standard output carries the protocol, so anything else written there goes to errors.
        Stream input = Console.OpenStandardInput(),
            output = Console.OpenStandardOutput();
        Console.SetOut(Console.Error);
        return Smolt
            .DebugAdapter.SmoltDebugAdapter.RunAsync(input, output)
            .GetAwaiter()
            .GetResult();
    }

    private static int RunPrompt()
    {
        using Terminal terminal = new();
        terminal.WriteBanner();
        SmoltLang smolt = new() { Imports = ImportPolicy.DotNet, Http = ScriptHttp.Unrestricted };
        if (!terminal.CanEdit)
        {
            Repl.Run(smolt, Console.In, Console.Out);
            return smolt.ExitCode ?? 0;
        }

        // The entry being run, for showing the line an error is on.
        string entry = "";
        Styles styles = Styles.ForTerminal();
        if (terminal.ColorErrors)
            ColorErrors(smolt, styles, file => file == null ? entry : ReadOrNull(file));
        smolt.FormatValue = value => styles.Value(value, LineEditor.Width());
        smolt.FormatHelp = line => styles.Help(line, LineEditor.Width());

        LineEditor editor = LineEditor.ForConsole(styles);
        editor.Remember(ReadHistory());

        // Ctrl+C while an entry runs stops it rather than the REPL; while typing, the editor reads it.
        CancellationTokenSource? running = null;
        Console.CancelKeyPress += (_, e) =>
        {
            if (running is { } run)
            {
                e.Cancel = true;
                run.Cancel();
            }
        };

        try
        {
            Repl.Run(
                smolt,
                (prompt, earlier) =>
                {
                    Console.TreatControlCAsInput = true;
                    try
                    {
                        string? line = editor.ReadLine(prompt, earlier);
                        entry = earlier + line + "\n";
                        return line;
                    }
                    finally
                    {
                        Console.TreatControlCAsInput = false;
                    }
                },
                () =>
                {
                    running?.Dispose();
                    running = new CancellationTokenSource();
                    return running.Token;
                }
            );
        }
        finally
        {
            running = null;
            WriteHistory(editor.History);
        }
        return smolt.ExitCode ?? 0;
    }

    /// <summary>Errors, warnings and log messages written in colour, with the line each error is on.</summary>
    private static void ColorErrors(SmoltLang smolt, Styles styles, Func<string?, string?> sourceOf)
    {
        smolt.FormatDiagnostic = diagnostic => styles.Diagnostic(diagnostic, sourceOf);
        smolt.Log = entry => Console.Error.WriteLine(styles.LogEntry(entry));
    }

    private static string? ReadOrNull(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Where the REPL keeps the lines typed, between sessions: beside the user's modules folder.</summary>
    private static string HistoryPath =>
        Path.Combine(
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData),
            "Smolt",
            "history"
        );

    private static IEnumerable<string> ReadHistory() =>
        ReadOrNull(HistoryPath)?.ReplaceLineEndings("\n").Split('\n') ?? [];

    private static void WriteHistory(IReadOnlyList<string> lines)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath)!);
            File.WriteAllText(HistoryPath, string.Join("\n", lines) + "\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The history is a convenience; a session goes on without it.
        }
    }
}
