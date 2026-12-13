using System.Text;
using Smolt.Tooling;

namespace Smolt;

/// <summary>smolt fmt: formats scripts in place, or with --check lists those not formatted.</summary>
public static class FormatCommand
{
    /// <summary>Exit code when --check finds a script that isn't formatted.</summary>
    public const int NotFormatted = 1;

    /// <summary>Exit code when a script has syntax errors, so it couldn't be formatted.</summary>
    public const int SyntaxErrors = 65;

    // Folders that hold build output or tools' state rather than scripts.
    private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin",
        "obj",
        "node_modules",
    };

    public static int Run(string[] args, TextWriter output, TextWriter errors)
    {
        bool check = args.Contains("--check");
        string[] paths = args.Where(a => a != "--check").ToArray();
        if (paths.Length == 0)
        {
            errors.WriteLine("Name the scripts or folders to format.");
            errors.WriteLine(Program.Usage);
            return Program.UsageError;
        }

        List<string> files = [];
        foreach (string path in paths)
        {
            if (Directory.Exists(path))
            {
                files.AddRange(ScriptsIn(path));
            }
            else if (File.Exists(path))
            {
                files.Add(path);
            }
            else
            {
                errors.WriteLine($"Can't find '{path}'.");
                return Program.UsageError;
            }
        }

        int unformatted = 0,
            broken = 0;
        foreach (string file in files)
        {
            byte[] bytes = File.ReadAllBytes(file);
            bool bom = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
            string source = new UTF8Encoding(false).GetString(
                bytes,
                bom ? 3 : 0,
                bytes.Length - (bom ? 3 : 0)
            );

            string? formatted = Formatter.TryFormat(source);
            if (formatted == null)
            {
                errors.WriteLine($"{file}: has syntax errors, so it was left as it is.");
                broken++;
            }
            else if (formatted != source)
            {
                unformatted++;
                if (check)
                {
                    output.WriteLine($"{file}: not formatted");
                }
                else
                {
                    File.WriteAllText(file, formatted, new UTF8Encoding(bom));
                    output.WriteLine($"{file}: formatted");
                }
            }
        }

        if (broken > 0)
            return SyntaxErrors;
        return check && unformatted > 0 ? NotFormatted : 0;
    }

    private static IEnumerable<string> ScriptsIn(string folder)
    {
        foreach (
            string file in Directory.EnumerateFiles(folder, "*.smolt").Order(StringComparer.Ordinal)
        )
            yield return file;

        foreach (
            string child in Directory.EnumerateDirectories(folder).Order(StringComparer.Ordinal)
        )
        {
            string name = Path.GetFileName(child);
            if (name.StartsWith('.') || Skipped.Contains(name))
                continue;
            foreach (string file in ScriptsIn(child))
                yield return file;
        }
    }
}
