namespace Smolt.Runtime;

/// <summary>
/// A local scope at runtime: a fixed array of slots, laid out by the Resolver.
/// Globals live separately in <see cref="Globals"/>.
/// </summary>
public sealed class Environment(Environment? enclosing, int slotCount)
{
    private static readonly SmoltObject?[] NoSlots = [];

    // Unassigned slots are null and read as nil.
    public readonly SmoltObject?[] Values = slotCount == 0 ? NoSlots : new SmoltObject?[slotCount];

    public Environment? Enclosing { get; } = enclosing;

    public Environment Ancestor(int distance)
    {
        Environment environment = this;
        for (int i = 0; i < distance; i++)
            environment = environment.Enclosing!;

        return environment;
    }
}

/// <summary>Holds a global's value; AST nodes cache the cell after the first lookup.</summary>
internal sealed class GlobalCell(SmoltObject value)
{
    public SmoltObject Value = value;
}

/// <summary>Global variables, looked up by name.</summary>
public sealed class Globals
{
    private readonly Dictionary<string, GlobalCell> cells = new();

    public void Clear() => cells.Clear();

    /// <summary>Defines or redefines a global. Redefinition keeps the same cell, so cached lookups stay valid.</summary>
    public void Define(string name, SmoltObject value)
    {
        if (cells.TryGetValue(name, out GlobalCell? cell))
            cell.Value = value;
        else
            cells[name] = new GlobalCell(value);
    }

    internal GlobalCell? Find(string name) => cells.GetValueOrDefault(name);

    public bool TryGet(string name, out SmoltObject value)
    {
        if (cells.TryGetValue(name, out GlobalCell? cell))
        {
            value = cell.Value;
            return true;
        }

        value = SmoltObject.Nil;
        return false;
    }

    public IEnumerable<string> Names => cells.Keys;
}
