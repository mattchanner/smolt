namespace Smolt.Tooling;

/// <summary>Where a name a script reads comes from.</summary>
public enum FreeReadKind
{
    /// <summary>A global, module or type the host added.</summary>
    Host,

    /// <summary>A standard built-in, such as Math or print.</summary>
    Builtin,

    /// <summary>A name the script doesn't declare and nothing provides.</summary>
    Undeclared,
}

/// <summary>
/// A read of a name the script doesn't declare, with the members read on it: "plate.hcMean" is
/// Name "plate" and Path ["hcMean"]. The path ends at the first call or index.
/// </summary>
/// <param name="Line">The 1-based line of the name.</param>
/// <param name="Column">The 1-based column of the name.</param>
public sealed record FreeRead(
    string Name,
    IReadOnlyList<string> Path,
    FreeReadKind Kind,
    int Line,
    int Column
)
{
    /// <summary>Equal when every field is, comparing the paths name by name.</summary>
    public bool Equals(FreeRead? other) =>
        other is not null
        && Name == other.Name
        && Path.SequenceEqual(other.Path)
        && Kind == other.Kind
        && Line == other.Line
        && Column == other.Column;

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(Name);
        foreach (string member in Path)
            hash.Add(member);
        hash.Add(Kind);
        hash.Add(Line);
        hash.Add(Column);
        return hash.ToHashCode();
    }
}
