namespace Smolt.Runtime;

/// <summary>
/// A local scope at runtime: a fixed array of slots, laid out by the Resolver.
/// Globals live separately in <see cref="Globals"/>.
/// </summary>
/// <param name="names">The name in each slot, from the Resolver, so the debugger can show them.</param>
public sealed class Environment(Environment? enclosing, int slotCount, string[]? names = null)
{
    private static readonly SmoltObject?[] NoSlots = [];

    // Unassigned slots are null and read as nil.
    public readonly SmoltObject?[] Values = slotCount == 0 ? NoSlots : new SmoltObject?[slotCount];

    public Environment? Enclosing { get; } = enclosing;

    public string[] Names { get; } = names ?? [];

    internal static readonly string[] SelfNames = ["self"];
    internal static readonly string[] BaseNames = ["base"];

    public Environment Ancestor(int distance)
    {
        Environment environment = this;
        for (int i = 0; i < distance; i++)
            environment = environment.Enclosing!;

        return environment;
    }
}

/// <summary>Holds a global's value; a <see cref="GlobalBinding"/> caches the cell after the first lookup.</summary>
internal sealed class GlobalCell(SmoltObject value)
{
    public SmoltObject Value = value;
}

/// <summary>
/// How one compiled file's code reaches its globals in one interpreter: the file's
/// <see cref="Globals"/>, and a cell for each global name the file uses, numbered by the
/// Resolver (a global reference's Slot) and filled in on first use. The syntax tree holds only
/// the numbers, so a compiled script can be shared; the cells belong to the run.
/// </summary>
internal sealed class GlobalBinding(Globals globals, int count)
{
    private static readonly GlobalCell?[] NoCells = [];

    public readonly Globals Globals = globals;
    public readonly GlobalCell?[] Cells = count == 0 ? NoCells : new GlobalCell?[count];
}

/// <summary>Global variables, looked up by name.</summary>
public sealed class Globals
{
    private readonly Dictionary<string, GlobalCell> cells = new();

    public void Clear() => cells.Clear();

    /// <summary>Defines or redefines a global. Redefinition keeps the same cell, so cells already bound stay valid.</summary>
    public void Define(string name, SmoltObject value)
    {
        if (cells.TryGetValue(name, out GlobalCell? cell))
            cell.Value = value;
        else
            cells[name] = new GlobalCell(value);
    }

    internal GlobalCell? Find(string name) => cells.GetValueOrDefault(name);

    public void Remove(string name) => cells.Remove(name);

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
