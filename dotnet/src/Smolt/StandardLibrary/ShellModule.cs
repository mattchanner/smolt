using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Smolt.Modules;

namespace Smolt.StandardLibrary;

[SmoltModule("Shell")]
[Doc(
    """
    Runs other programs and waits for them. Shell.run starts a program with a list of arguments,
    which need no quoting; Shell.sh runs a command line through the system's shell (cmd on
    Windows, sh elsewhere), for pipes and redirection. Both return a ShellResult: check its ok or
    code, since a program that fails is not an error. Options: "cwd" (the folder to run in,
    relative to the script's), "input" (text for the program's standard input), "env" (a map of
    environment variables to add, nil to remove one), "timeout" in seconds, and "echo" (true to
    print the program's output as it comes, as well as keeping it).
    """
)]
public static class ShellModule
{
    private static readonly string[] OptionNames = ["cwd", "input", "env", "timeout", "echo"];

    [Doc(
        "Runs a program with a list of arguments and waits for it to finish: Shell.run(\"git\", [\"status\", \"--short\"])."
    )]
    public static ShellResult Run(
        IScriptContext script,
        string program,
        IList<string>? args = null,
        IDictionary<string, object?>? options = null
    )
    {
        ProcessStartInfo info = new(program);
        foreach (string arg in args ?? [])
            info.ArgumentList.Add(arg);
        return Start(script, info, $"\"{program}\"", options);
    }

    [Doc(
        "Runs a command line through the system's shell (cmd on Windows, sh elsewhere) and waits for it to finish: Shell.sh(\"git log --oneline | head -5\")."
    )]
    public static ShellResult Sh(
        IScriptContext script,
        string command,
        IDictionary<string, object?>? options = null
    )
    {
        ProcessStartInfo info;
        if (OperatingSystem.IsWindows())
        {
            // cmd takes the rest of its command line as written: /s keeps the quotes around it.
            info = new ProcessStartInfo("cmd.exe") { Arguments = $"/d /s /c \"{command}\"" };
        }
        else
        {
            info = new ProcessStartInfo("/bin/sh");
            info.ArgumentList.Add("-c");
            info.ArgumentList.Add(command);
        }

        return Start(script, info, "the shell", options);
    }

    private static ShellResult Start(
        IScriptContext script,
        ProcessStartInfo info,
        string what,
        IDictionary<string, object?>? options
    )
    {
        options ??= new Dictionary<string, object?>();
        if (options.Keys.FirstOrDefault(k => !OptionNames.Contains(k)) is { } unknown)
            throw new ScriptError(
                $"Shell has no option \"{unknown}\". The options are {string.Join(", ", OptionNames)}."
            );

        string folder = Option(options, "cwd") switch
        {
            null => script.ResolvePath("."),
            string path => script.ResolvePath(path),
            var other => throw new ScriptError(
                $"The cwd must be a folder's path, not {FileModule.Printed(other)}."
            ),
        };
        if (!Directory.Exists(folder))
            throw new ScriptError($"There's no folder {folder} to run {what} in.");

        string? input = Option(options, "input") switch
        {
            null => null,
            string text => text,
            var other => throw new ScriptError(
                $"The input must be a string, not {FileModule.Printed(other)}."
            ),
        };

        double? timeout = Option(options, "timeout") switch
        {
            null => null,
            decimal seconds when seconds > 0 => (double)seconds,
            double seconds when seconds > 0 => seconds,
            var other => throw new ScriptError(
                $"The timeout must be a number of seconds above 0, not {FileModule.Printed(other)}."
            ),
        };

        bool echo = Option(options, "echo") switch
        {
            null => false,
            bool value => value,
            var other => throw new ScriptError(
                $"The echo option must be true or false, not {FileModule.Printed(other)}."
            ),
        };

        info.WorkingDirectory = folder;
        info.UseShellExecute = false;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.RedirectStandardInput = true;
        SetEnvironment(info, Option(options, "env"));

        Process process;
        try
        {
            process = Process.Start(info)
                ?? throw new ScriptError($"Can't run {what}: it didn't start.");
        }
        catch (Win32Exception e)
        {
            throw new ScriptError($"Can't run {what}: {e.Message}", e);
        }

        using Process _ = process;
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(
            script.Cancellation
        );
        if (timeout is { } limit)
            stop.CancelAfter(TimeSpan.FromSeconds(limit));

        // Stopping the script, or the timeout, ends the program and what it started, which
        // closes its output so the reads below finish.
        using CancellationTokenRegistration kill = stop.Token.Register(() => Kill(process));
        try
        {
            Task writing = Task.Run(() => Feed(process, input));
            Task<string> errors = process.StandardError.ReadToEndAsync();
            string output = echo
                ? Echo(process, script.Output)
                : process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            writing.Wait();

            if (stop.IsCancellationRequested)
            {
                script.Cancellation.ThrowIfCancellationRequested();
                throw new ScriptError($"{Capitalised(what)} took longer than {timeout} seconds.");
            }

            return new ShellResult(process.ExitCode, output, errors.Result);
        }
        finally
        {
            // An error while echoing, such as an output limit, leaves nothing running.
            Kill(process);
        }
    }

    private static object? Option(IDictionary<string, object?> options, string name) =>
        options.TryGetValue(name, out object? value) ? value : null;

    private static string Capitalised(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    private static void SetEnvironment(ProcessStartInfo info, object? env)
    {
        switch (env)
        {
            case null:
                return;
            case IDictionary<string, object?> variables:
                foreach ((string name, object? value) in variables)
                {
                    if (value == null)
                        info.Environment.Remove(name);
                    else if (value is string text)
                        info.Environment[name] = text;
                    else
                        throw new ScriptError(
                            $"The env value for {name} must be a string or nil, not {FileModule.Printed(value)}."
                        );
                }
                return;
            default:
                throw new ScriptError(
                    $"The env option must be a map of names to strings, not {FileModule.Printed(env)}."
                );
        }
    }

    private static void Feed(Process process, string? input)
    {
        try
        {
            if (input != null)
                process.StandardInput.Write(input);
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // The program ended without reading all of its input.
        }
    }

    private static string Echo(Process process, TextWriter output)
    {
        StringBuilder text = new();
        while (process.StandardOutput.ReadLine() is { } line)
        {
            text.Append(line).Append('\n');
            output.WriteLine(line);
        }

        return text.ToString();
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // It ended on its own meanwhile.
        }
        catch (Win32Exception)
        {
            // It is ending, or can't be ended: nothing more to do.
        }
    }
}

[Doc("What a program run by Shell.run or Shell.sh did: its exit code and output.")]
public sealed class ShellResult(int code, string output, string errors)
{
    [Doc("The program's exit code: 0 usually means it succeeded.")]
    public int Code { get; } = code;

    [Doc("True when the exit code is 0.")]
    public bool Ok => Code == 0;

    [Doc("What the program wrote to standard output.")]
    public string Output { get; } = output;

    [Doc("What the program wrote to standard error.")]
    public string Errors { get; } = errors;

    [Doc("The output's lines, without their line breaks; a last empty line is left out.")]
    public List<string> Lines()
    {
        List<string> lines = [.. Output.Split('\n').Select(line => line.TrimEnd('\r'))];
        if (lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    public override string ToString() => $"<ShellResult {Code}>";
}
