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
    DotNet
}
