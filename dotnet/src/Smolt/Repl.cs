using System.Text;

namespace Smolt;

/// <summary>
/// The read-eval-print loop. Each entry runs as soon as it is complete, so "1 + 2" runs at
/// the first Enter; an entry left open, such as "fun f() {", carries on at a "... " prompt
/// until it is. An empty line runs whatever has been typed, as a way out if more lines were
/// expected. Globals persist between entries, an expression on its own prints its value,
/// and errors don't end the session; the end of input does.
/// </summary>
public static partial class Repl
{
    public const string Prompt = "> ";
    public const string MorePrompt = "... ";

    private static string QuitKeys => OperatingSystem.IsWindows() ? "Ctrl+Z then Enter" : "Ctrl+D";

    public static void Run(SmoltLang smolt, TextReader input, TextWriter prompts) =>
        Run(smolt, (prompt, _) =>
        {
            prompts.Write(prompt);
            prompts.Flush();
            return input.ReadLine();
        });

    /// <summary>
    /// The loop, reading each line with <paramref name="read"/>, which shows the prompt itself:
    /// the command line's line editor, which colours what is typed. It may throw
    /// <see cref="OperationCanceledException"/> to drop the entry being typed (Ctrl+C), and the
    /// loop starts a new one.
    /// </summary>
    /// <param name="cancellation">
    /// Gives the token each entry runs with, made as it starts: Ctrl+C cancels it to stop a
    /// script that runs on. Null runs every entry with none.
    /// </param>
    public static void Run(
        SmoltLang smolt,
        ReplReader read,
        Func<CancellationToken>? cancellation = null
    )
    {
        smolt.ShowExpressionValues = true;
        while (true)
        {
            StringBuilder entry = new();
            string prompt = Prompt;
            bool ended = false;
            try
            {
                while (true)
                {
                    string? line = read(prompt, entry.ToString());
                    if (line == null)
                    {
                        ended = true;
                        break;
                    }

                    if (line.Trim().Length == 0)
                    {
                        if (entry.Length > 0)
                            break;
                        continue;
                    }

                    entry.AppendLine(line);
                    if (SmoltLang.IsComplete(entry.ToString()))
                        break;
                    prompt = MorePrompt;
                }
            }
            catch (OperationCanceledException)
            {
                continue;
            }

            if (entry.Length > 0)
                smolt.Run(entry.ToString(), cancellation?.Invoke() ?? default);

            // Env.exit ends the session; its code is in smolt.ExitCode.
            if (ended || smolt.ExitCode != null)
                return;
        }
    }
}

/// <summary>
/// Reads one line of a REPL entry: shows <paramref name="prompt"/> and returns what is typed,
/// without its line break, or null at the end of input.
/// </summary>
/// <param name="entry">The entry's lines so far, each ending in a line break; empty on its first line.</param>
public delegate string? ReplReader(string prompt, string entry);
