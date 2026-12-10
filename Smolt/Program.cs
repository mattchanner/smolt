using System.Text;

namespace Smolt;

public static class Program
{
    public static int Main(string[] args)
    {
        return args.Length == 0 ? RunPrompt() : RunFile(args[0], args[1..]);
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
