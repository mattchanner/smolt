using System.Text;

namespace Smolt;

public static class Program
{
    public static int Main(string[] args)
    {
        switch (args.Length)
        {
            case 0:
                return RunPrompt();
            case 1:
                return RunFile(args[0]);
            default:
                Console.Error.WriteLine("Usage: smolt [script]");
                return 64;
        }
    }

    private static int RunFile(string path)
    {
        // Buffer stdout: Console's own writer flushes on every line, which dominates
        // the run time of print-heavy scripts.
        using StreamWriter output = new(Console.OpenStandardOutput(), new UTF8Encoding(false), 64 * 1024);
        SmoltLang smolt = new(output, Console.Error) { BaseDirectory = Path.GetDirectoryName(Path.GetFullPath(path)) };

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
