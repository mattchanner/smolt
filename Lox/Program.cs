using System.Text;

namespace Lox;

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
                Console.Error.WriteLine("Usage: lox [script]");
                return 64;
        }
    }

    private static int RunFile(string path)
    {
        // Buffer stdout: Console's own writer flushes on every line, which dominates
        // the run time of print-heavy scripts.
        using StreamWriter output = new(Console.OpenStandardOutput(), new UTF8Encoding(false), 64 * 1024);
        LoxLang lox = new(output, Console.Error) { BaseDirectory = Path.GetDirectoryName(Path.GetFullPath(path)) };

        lox.Run(File.ReadAllText(path));

        if (lox.HasError) return 65;
        if (lox.HasRuntimeError) return 70;
        return 0;
    }

    /// <summary>
    /// Reads input until an empty line, then runs it. Globals persist between
    /// entries and errors don't end the session; end of input does.
    /// </summary>
    private static int RunPrompt()
    {
        LoxLang lox = new();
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
                lox.Run(buffer.ToString());
        }

        return 0;
    }
}
