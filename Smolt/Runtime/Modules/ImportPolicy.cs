namespace Smolt.Runtime;

/// <summary>What a script may import.</summary>
public enum ImportPolicy
{
    /// <summary>Other scripts and .NET assemblies, which run code of their own.</summary>
    All,

    /// <summary>Other scripts only.</summary>
    Scripts,

    /// <summary>Nothing: import is an error.</summary>
    None
}
