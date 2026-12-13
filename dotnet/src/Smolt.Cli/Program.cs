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
            string version = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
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

        TestOptions options = new() { Only = testArguments[1..], Json = args[1..].Contains("--json"), Imports = ImportPolicy.DotNet };
        return TestRunner.Run(script, Console.Out, Console.Error, options);
    }

    /// <param name="arguments">The arguments after the script's name, which the script reads as Env.args.</param>
    private static int RunFile(string path, string[] arguments)
    {
        // Buffer stdout: Console's own writer flushes on every line, which dominates
        // the run time of print-heavy scripts.
        using StreamWriter output = new(Console.OpenStandardOutput(), new UTF8Encoding(false), 64 * 1024);
        SmoltLang smolt = new(output, Console.Error)
        {
            BaseDirectory = Path.GetDirectoryName(Path.GetFullPath(path)),
            Arguments = arguments,
            // Scripts run from the command line may use .NET namespaces: the user runs them as programs.
            Imports = ImportPolicy.DotNet
        };

        smolt.Run(File.ReadAllText(path));

        if (smolt.HasError) return 65;
        if (smolt.HasRuntimeError) return 70;
        return 0;
    }

    private static int RunLanguageServer()
    {
        // Standard output carries the protocol, so anything else written there goes to errors.
        Stream input = Console.OpenStandardInput(), output = Console.OpenStandardOutput();
        Console.SetOut(Console.Error);
        return Smolt.LanguageServer.SmoltLanguageServer.RunAsync(input, output).GetAwaiter().GetResult();
    }

    private static int RunDebugAdapter()
    {
        // Standard output carries the protocol, so anything else written there goes to errors.
        Stream input = Console.OpenStandardInput(), output = Console.OpenStandardOutput();
        Console.SetOut(Console.Error);
        return Smolt.DebugAdapter.SmoltDebugAdapter.RunAsync(input, output).GetAwaiter().GetResult();
    }

    private static int RunPrompt()
    {
        Terminal.WriteBanner();
        Repl.Run(new SmoltLang { Imports = ImportPolicy.DotNet }, Console.In, Console.Out);
        return 0;
    }
}
