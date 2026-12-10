using System.Text;

namespace Smolt;

public static class Program
{
    /// <summary>Exit code for a command line that names no script that can be run.</summary>
    public const int UsageError = 64;

    public const string Usage = """
        Usage:
          smolt                      start the REPL
          smolt script.smolt [args]  run a script; it reads the arguments as Env.args
          smolt --help               show this message
        """;

    public static int Main(string[] args)
    {
        if (args.Length == 0)
            return RunPrompt();

        if (args[0] is "-h" or "--help" or "/?")
        {
            Console.WriteLine(Usage);
            return 0;
        }

        if (!File.Exists(args[0]))
        {
            Console.Error.WriteLine($"Can't find the script '{args[0]}'.");
            Console.Error.WriteLine(Usage);
            return UsageError;
        }

        return RunFile(args[0], args[1..]);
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
            Arguments = arguments
        };

        smolt.Run(File.ReadAllText(path));

        if (smolt.HasError) return 65;
        if (smolt.HasRuntimeError) return 70;
        return 0;
    }

    private static int RunPrompt()
    {
        Console.Write(Repl.Banner);
        Repl.Run(new SmoltLang(), Console.In, Console.Out);
        return 0;
    }
}
