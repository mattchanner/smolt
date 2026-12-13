namespace Smolt.Runtime;

/// <summary>
/// A local scope at runtime: a fixed array of slots, laid out by the Resolver.
/// Globals live separately in <see cref="Globals"/>.
/// </summary>
/// <param name="names">The name in each slot, from the Resolver, so the debugger can show them.</param>
public sealed class Environment(Environment? enclosing, int slotCount, string[]? names = null)
{
    private static readonly SmoltObject[] NoSlots = [];

    // Unassigned slots hold default, which is nil.
    public readonly SmoltObject[] Values = slotCount == 0 ? NoSlots : new SmoltObject[slotCount];

    public Environment? Enclosing { get; } = enclosing;

    public string[] Names { get; } = names ?? [];

    /// <summary>The one scope with no slots and nothing enclosing it, shared by every run.</summary>
    private static readonly Environment EmptyRoot = new(null, 0);

    // The shared scope with no slots directly inside this one, made when first needed.
    private Environment? emptyChild;

    /// <summary>
    /// A scope for a node the Resolver gave <paramref name="slotCount"/> slots. A scope with no
    /// slots can't hold anything, so each enclosing scope shares one rather than a loop body
    /// making a new one every pass; it still counts as a scope, so depths stay as resolved.
    /// </summary>
    public static Environment Scope(Environment? enclosing, int slotCount, string[]? names = null)
    {
        if (slotCount > 0)
            return new Environment(enclosing, slotCount, names);

        return enclosing == null
            ? EmptyRoot
            : enclosing.emptyChild ??= new Environment(enclosing, 0);
    }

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

    /// <summary>Forgets the cells looked up, so each name is found again on its next use.</summary>
    public void Forget() => Array.Clear(Cells);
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

    /// <summary>Each name with its cell and the value in it now, for a snapshot.</summary>
    internal (string Name, GlobalCell Cell, SmoltObject Value)[] CopyCells() =>
        [.. cells.Select(entry => (entry.Key, entry.Value, entry.Value.Value))];

    /// <summary>
    /// Puts the globals back as a snapshot copied them: the same cells under the same names,
    /// holding the same values, and no others. Returns whether a name was added, removed or
    /// given a new cell since, which leaves cells bound in a <see cref="GlobalBinding"/> to be forgotten.
    /// </summary>
    internal bool PutBack((string Name, GlobalCell Cell, SmoltObject Value)[] copied)
    {
        bool changed =
            cells.Count != copied.Length
            || copied.Any(entry =>
                !ReferenceEquals(cells.GetValueOrDefault(entry.Name), entry.Cell)
            );
        if (changed)
        {
            cells.Clear();
            foreach ((string name, GlobalCell cell, _) in copied)
                cells[name] = cell;
        }

        foreach ((_, GlobalCell cell, SmoltObject value) in copied)
            cell.Value = value;

        return changed;
    }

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
