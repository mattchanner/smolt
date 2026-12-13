namespace Smolt.Runtime;

/// <summary>What a script may import.</summary>
public enum ImportPolicy
{
    /// <summary>Other scripts and .NET assemblies, which run code of their own.</summary>
    All,

    /// <summary>Other scripts only.</summary>
    Scripts,

    /// <summary>Nothing: import is an error.</summary>
    None,

    /// <summary>
    /// What <see cref="All"/> allows, and .NET namespaces too ('import dotnet "System.Text" as text;'),
    /// whose public types the script can then create and call. This undoes any sandboxing: a script
    /// can reach files, processes and the network whatever built-ins it was given.
    /// </summary>
    DotNet,
}

/// <summary>What a script is told when its host's <see cref="ImportPolicy"/> refuses an import; the editor says the same.</summary>
internal static class ImportRefusal
{
    public const string AnyFile = "This script can't import other files.";

    /// <summary>The refusal of an import, or null when the policy allows it. The path is where the import was found, if it was.</summary>
    public static string? Of(ImportPolicy policy, string written, bool dotNet, string? path) =>
        dotNet
            ? policy == ImportPolicy.DotNet
                ? null
                : $"This script can't import .NET namespaces such as '{written}': its host doesn't allow it."
            : policy == ImportPolicy.None
                ? AnyFile
                : policy == ImportPolicy.Scripts && path != null && ModuleLocator.IsAssembly(path)
                    ? $"This script can't import .NET assemblies such as '{Path.GetFileName(path)}'."
                    : null;
}
