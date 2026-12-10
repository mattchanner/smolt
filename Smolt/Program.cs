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

    /// <summary>
    /// Reads input until an empty line, then runs it. Globals persist between
    /// entries and errors don't end the session; end of input does. An expression
    /// on its own, such as "1 + 2" or "names.count()", prints its value.
    /// </summary>
    private static int RunPrompt()
    {
        SmoltLang smolt = new() { ShowExpressionValues = true };
        bool endOfInput = false;

        while (!endOfInput)
        {
            Console.Write("> ");

            StringBuilder buffer = new();
            while (true)
            {
                string? line = Console.ReadLine();

                if (line == null)
                {
                    endOfInput = true;
                    break;
                }

                if (line.Length == 0) break;

                buffer.AppendLine(line);
            }

            if (buffer.Length > 0)
                smolt.Run(buffer.ToString());
        }

        return 0;
    }
}
