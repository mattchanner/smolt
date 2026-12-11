using System.Text;

namespace Smolt;

/// <summary>
/// The read-eval-print loop. Each entry runs as soon as it is complete, so "1 + 2" runs at
/// the first Enter; an entry left open, such as "fun f() {", carries on at a "... " prompt
/// until it is. An empty line runs whatever has been typed, as a way out if more lines were
/// expected. Globals persist between entries, an expression on its own prints its value,
/// and errors don't end the session; the end of input does.
/// </summary>
public static class Repl
{
    public const string Prompt = "> ";
    public const string MorePrompt = "... ";

    /// <summary>Shown when the REPL starts: a smolt, the language's name, and how to leave.</summary>
    public static string Banner => $"""

                             _                 o
                   __.--~~~~/ \~~~~--.__     O
        \`.     .-'   .   '   .   ' )   '-.   o
         \  `. /   0     0     0    )  (@)  \
          >   (  .   '   .   '   .  )       _> 
         /  .' \   0     0     0    )  \__/ /     
        /.'     '-.   '   .   '   . )    .-'
                   ''--..___/\___..--''           
        
        - smolt -
        a small scripting language

        {QuitKeys} to quit

        """;

    private static string QuitKeys => OperatingSystem.IsWindows() ? "Ctrl+Z then Enter" : "Ctrl+D";

    public static void Run(SmoltLang smolt, TextReader input, TextWriter prompts)
    {
        smolt.ShowExpressionValues = true;
        while (true)
        {
            prompts.Write(Prompt);
            prompts.Flush();

            StringBuilder entry = new();
            while (true)
            {
                string? line = input.ReadLine();
                if (line == null)
                {
                    Execute(smolt, entry);
                    return;
                }

                if (line.Trim().Length == 0)
                {
                    if (entry.Length > 0)
                        break;

                    prompts.Write(Prompt);
                    prompts.Flush();
                    continue;
                }

                entry.AppendLine(line);
                if (SmoltLang.IsComplete(entry.ToString()))
                    break;

                prompts.Write(MorePrompt);
                prompts.Flush();
            }

            Execute(smolt, entry);
        }
    }

    private static void Execute(SmoltLang smolt, StringBuilder entry)
    {
        if (entry.Length > 0)
            smolt.Run(entry.ToString());
    }
}
