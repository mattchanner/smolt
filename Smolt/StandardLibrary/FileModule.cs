using Smolt.Modules;
using Smolt.Runtime;

namespace Smolt.StandardLibrary;

[SmoltModule("File")]
[Doc("Reading and writing text files. Relative paths start from the script's folder.")]
public static class FileModule
{
    [Doc("Returns the whole file as a string.")]
    public static string Read(IScriptContext script, string path) => Io(script, path, "read", File.ReadAllText);

    [Doc("Returns the file's lines as a list of strings.")]
    public static string[] Lines(IScriptContext script, string path) => Io(script, path, "read", File.ReadAllLines);

    [Doc("Writes text to a file, replacing anything already there.")]
    public static void Write(IScriptContext script, string path, object? text) =>
        Io(script, path, "write", full => { File.WriteAllText(full, Printed(text)); return 0; });

    [Doc("Adds text to the end of a file, creating it if needed.")]
    public static void Append(IScriptContext script, string path, object? text) =>
        Io(script, path, "write", full => { File.AppendAllText(full, Printed(text)); return 0; });

    [Doc("Returns true if the file exists.")]
    public static bool Exists(IScriptContext script, string path) => File.Exists(script.ResolvePath(path));

    /// <summary>Runs a file operation, reporting a failure as "Can't read 'name': why".</summary>
    internal static T Io<T>(IScriptContext script, string path, string verb, Func<string, T> action)
    {
        try
        {
            return action(script.ResolvePath(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new ScriptError($"Can't {verb} '{path}': {e.Message}", e);
        }
    }

    /// <summary>A value as print shows it, so File.write(path, 42) writes "42".</summary>
    internal static string Printed(object? value) => Interop.FromClr(value).ToString();
}
