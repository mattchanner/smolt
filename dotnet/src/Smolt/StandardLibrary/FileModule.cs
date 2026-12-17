using Smolt.Modules;
using Smolt.Runtime;

namespace Smolt.StandardLibrary;

[SmoltModule("File")]
[Doc("Reading, writing, copying and moving files. Relative paths start from the script's folder.")]
public static class FileModule
{
    [Doc("Returns the whole file as a string.")]
    public static string Read(IScriptContext script, string path) =>
        Io(script, path, "read", full => Reserved(script, full, File.ReadAllText));

    [Doc("Returns the file's lines as a list of strings.")]
    public static string[] Lines(IScriptContext script, string path) =>
        Io(script, path, "read", full => Reserved(script, full, File.ReadAllLines));

    [Doc("Writes text to a file, replacing anything already there.")]
    public static void Write(IScriptContext script, string path, object? text) =>
        Io(script, path, "write", full =>
        {
            File.WriteAllText(full, Printed(text));
            return 0;
        });

    [Doc("Adds text to the end of a file, creating it if needed.")]
    public static void Append(IScriptContext script, string path, object? text) =>
        Io(script, path, "write", full =>
        {
            File.AppendAllText(full, Printed(text));
            return 0;
        });

    [Doc(
        "Returns the whole file as a list of bytes: numbers from 0 to 255. See the Bytes module for reading numbers and text from them."
    )]
    public static byte[] ReadBytes(IScriptContext script, string path) =>
        Io(script, path, "read", full =>
            Reserved(script, full, File.ReadAllBytes, Interpreter.BytesPerItem)
        );

    [Doc(
        "Writes a list of bytes (numbers from 0 to 255) to a file, replacing anything already there."
    )]
    public static void WriteBytes(IScriptContext script, string path, byte[] bytes) =>
        Io(script, path, "write", full =>
        {
            File.WriteAllBytes(full, bytes);
            return 0;
        });

    [Doc(
        "Adds a list of bytes (numbers from 0 to 255) to the end of a file, creating it if needed."
    )]
    public static void AppendBytes(IScriptContext script, string path, byte[] bytes) =>
        Io(script, path, "write", full =>
        {
            using FileStream stream = new(full, FileMode.Append);
            stream.Write(bytes);
            return 0;
        });

    [Doc("Returns true if the file exists.")]
    public static bool Exists(IScriptContext script, string path) =>
        File.Exists(Allowed(script, path, write: false));

    [Doc("Copies a file. It is an error if the copy is there already, unless overwrite is true.")]
    public static void Copy(
        IScriptContext script,
        string from,
        string to,
        bool overwrite = false
    ) => Io(script, from, "copy", full =>
        {
            File.Copy(full, Allowed(script, to, write: true), overwrite);
            return 0;
        });

    [Doc(
        "Moves or renames a file. It is an error if there is a file there already, unless overwrite is true."
    )]
    public static void Move(
        IScriptContext script,
        string from,
        string to,
        bool overwrite = false
    ) => Io(script, from, "move", full =>
        {
            File.Move(full, Allowed(script, to, write: true), overwrite);
            return 0;
        });

    [Doc(
        "Makes a new empty file in the folder for temporary files (Env.temp) and returns its full path; give an extension such as \".csv\" to end its name with it. Delete it when done."
    )]
    public static string Temp(IScriptContext script, string extension = "")
    {
        if (extension.Length > 0 && !extension.StartsWith('.'))
            extension = "." + extension;
        if (extension.IndexOfAny([.. Path.GetInvalidFileNameChars(), '/', '\\']) >= 0)
            throw new ScriptError($"\"{extension}\" isn't an extension a file can have.");

        string path = Path.Combine(Path.GetTempPath(), $"smolt-{Guid.NewGuid():N}{extension}");
        return Io(script, path, "create", full =>
        {
            using (new FileStream(full, FileMode.CreateNew)) { }
            return full;
        });
    }

    [Doc("Deletes a file. A file that isn't there is not an error.")]
    public static void Delete(IScriptContext script, string path) =>
        Io(script, path, "delete", full =>
        {
            File.Delete(full);
            return 0;
        });

    [Doc("Returns the size of a file in bytes.")]
    public static long Size(IScriptContext script, string path) =>
        Io(script, path, "read", full =>
            new FileInfo(full) is { Exists: true } info
                ? info.Length
                : throw new FileNotFoundException("The file doesn't exist.")
        );

    [Doc(
        "Returns when a file was last changed, in seconds since 1 January 1970 (UTC), as clock() gives the time now."
    )]
    public static double Modified(IScriptContext script, string path) =>
        Io(script, path, "read", full =>
            File.Exists(full)
                ? (File.GetLastWriteTimeUtc(full) - DateTime.UnixEpoch).TotalSeconds
                : throw new FileNotFoundException("The file doesn't exist.")
        );

    /// <summary>
    /// Under a memory limit, reserves room for what a file becomes before reading it: two bytes
    /// a character for text, or a value per byte for a list of bytes.
    /// </summary>
    private static T Reserved<T>(
        IScriptContext script,
        string full,
        Func<string, T> read,
        long perByte = sizeof(char)
    )
    {
        if (
            script is Interpreter { MaxMemory: not null } interpreter
            && new FileInfo(full) is { Exists: true } info
        )
            interpreter.Reserve(perByte * info.Length);
        return read(full);
    }

    /// <summary>
    /// A path written in the script as a full path, refused when the host's
    /// <see cref="ScriptFiles"/> doesn't let the script reach it (or change it, for a write).
    /// </summary>
    internal static string Allowed(IScriptContext script, string path, bool write)
    {
        string full = script.ResolvePath(path);
        if (script is Interpreter { Files: { } files })
            files.Check(full, path, write);
        return full;
    }

    /// <summary>Runs a file operation, reporting a failure as "Can't read 'name': why".</summary>
    internal static T Io<T>(IScriptContext script, string path, string verb, Func<string, T> action)
    {
        try
        {
            return action(Allowed(script, path, write: verb is not ("read" or "list" or "copy")));
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or NotSupportedException
            )
        {
            throw new ScriptError($"Can't {verb} '{path}': {e.Message}", e);
        }
    }

    /// <summary>A value as print shows it, so File.write(path, 42) writes "42".</summary>
    internal static string Printed(object? value) => Interop.FromClr(value).ToString();
}
