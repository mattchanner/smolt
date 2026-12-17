using Smolt.Modules;
using Smolt.Runtime;

namespace Smolt.StandardLibrary;

[SmoltModule("Env")]
[Doc(
    "The script's surroundings: environment variables, the arguments it was run with, standard input and its exit code."
)]
public static class EnvModule
{
    [Doc(
        "Returns an environment variable's value, or the default (nil if not given) when it isn't set. Keep secrets such as client secrets here rather than in scripts."
    )]
    public static object? Get(string name, object? @default = null) =>
        System.Environment.GetEnvironmentVariable(name) ?? @default;

    [Doc(
        "Sets an environment variable for the rest of the script and the programs it runs; nil removes it."
    )]
    public static void Set(string name, string? value)
    {
        if (name.Length == 0 || name.Contains('='))
            throw new ScriptError($"\"{name}\" isn't a name an environment variable can have.");
        System.Environment.SetEnvironmentVariable(name, value);
    }

    [Doc(
        "Reads the rest of standard input as one string, such as what was piped in: cat data.csv | smolt report.smolt. Gives \"\" when there is none."
    )]
    public static string Stdin(IScriptContext script) => ((Interpreter)script).Input.ReadToEnd();

    [Doc(
        "Reads the rest of standard input as a list of lines, without their line breaks; a last empty line is left out."
    )]
    public static List<string> StdinLines(IScriptContext script)
    {
        string text = Stdin(script);
        List<string> lines = [.. text.Split('\n').Select(line => line.TrimEnd('\r'))];
        if (lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    [Doc(
        "The arguments given after the script's name on the command line, as a list of strings: smolt test.smolt staging gives [\"staging\"]."
    )]
    [Value]
    public static IReadOnlyList<string> Args(IScriptContext script) => script.Arguments;

    [Doc(
        "The operating system the script runs on: \"windows\", \"linux\", \"macos\", \"browser\" or \"other\"."
    )]
    public static string Os =>
        OperatingSystem.IsWindows() ? "windows"
        : OperatingSystem.IsLinux() ? "linux"
        : OperatingSystem.IsMacOS() ? "macos"
        : OperatingSystem.IsBrowser() ? "browser"
        : "other";

    [Doc("The user's home folder, such as C:\\Users\\ada or /home/ada.")]
    public static string Home =>
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);

    [Doc("The folder for temporary files. File.temp() makes a new file there.")]
    public static string Temp => Path.TrimEndingDirectorySeparator(Path.GetTempPath());

    [Doc(
        "Ends the script at once with an exit code, 0 (the default) for success: smolt returns it to the shell. Nothing catches it, and finally blocks don't run."
    )]
    public static void Exit(IScriptContext script, int code = 0)
    {
        if (code is < 0 or > 255)
            throw new ScriptError($"An exit code is from 0 to 255, not {code}.");
        ((Interpreter)script).Exit(code);
    }
}
