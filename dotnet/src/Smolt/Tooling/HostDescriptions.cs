namespace Smolt.Tooling;

/// <summary>
/// The host a script is written for, as an editor finds it: the <see cref="ImportedFiles"/> its
/// tooling uses, which carry the host's built-ins and import policy.
/// </summary>
/// <param name="Files">The analyses of imported files, and the built-ins and policy, for the script.</param>
/// <param name="DescriptionPath">The <c>smolt-host.json</c> that applies; null when none does.</param>
/// <param name="Problem">Why that file couldn't be read, in which case <paramref name="Files"/> has the standard built-ins; null otherwise.</param>
public sealed record ScriptHost(ImportedFiles Files, string? DescriptionPath, string? Problem);

/// <summary>
/// Finds the host description (<c>smolt-host.json</c>) for each script an editor has open, in
/// the script's folder or the folders above it, and keeps one <see cref="ImportedFiles"/> per
/// description, read again when the file changes. Scripts with no description share
/// <see cref="Default"/>, with the standard built-ins. Used by the language server and the
/// Smolt editor.
/// </summary>
/// <param name="readFile">Reads a script by full path, as for <see cref="ImportedFiles"/>.</param>
public sealed class HostDescriptions(Func<string, string?>? readFile = null)
{
    private readonly Dictionary<string, (DateTime Written, long Length, ScriptHost Host)> loaded =
        new(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal
        );
    private readonly object gate = new();

    /// <summary>The imported files of scripts no description applies to: the standard built-ins, and every import allowed.</summary>
    public ImportedFiles Default { get; } = new(readFile);

    /// <summary>The host for a script saved at a path; with no path, or no description above it, the default.</summary>
    public ScriptHost For(string? scriptPath)
    {
        string? path =
            scriptPath == null
                ? null
                : HostDescription.Find(Path.GetDirectoryName(Path.GetFullPath(scriptPath)));
        if (path == null)
            return new ScriptHost(Default, null, null);

        FileInfo file = new(path);
        lock (gate)
        {
            try
            {
                (DateTime written, long length) = (file.LastWriteTimeUtc, file.Length);
                if (
                    loaded.TryGetValue(path, out var known)
                    && known.Written == written
                    && known.Length == length
                )
                    return known.Host;

                ScriptHost host;
                try
                {
                    host = new ScriptHost(HostDescription.Load(path).Files(readFile), path, null);
                }
                catch (InvalidDataException e)
                {
                    host = new ScriptHost(Default, path, e.Message);
                }

                loaded[path] = (written, length, host);
                return host;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return new ScriptHost(Default, path, $"{path}: {e.Message}");
            }
        }
    }
}
