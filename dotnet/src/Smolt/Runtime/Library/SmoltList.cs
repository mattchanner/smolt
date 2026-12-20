namespace Smolt.Runtime;

/// <summary>
/// A Smolt list: its own items, or a .NET list the host gave (a List&lt;T&gt; or other writable
/// IList&lt;T&gt;), used in place, so changes reach the host's list.
/// </summary>
public class SmoltList
{
    public SmoltList(IEnumerable<SmoltObject> items)
    {
        Items = new List<SmoltObject>(items);
    }

    public SmoltList(SmoltList first, SmoltList second)
    {
        List<SmoltObject> items = new(first.Items.Count + second.Items.Count);
        items.AddRange(first.Items);
        items.AddRange(second.Items);
        Items = items;
    }

    public SmoltList(SmoltList first, params SmoltObject[] rest)
    {
        List<SmoltObject> items = new(first.Items.Count + rest.Length);
        items.AddRange(first.Items);
        items.AddRange(rest);
        Items = items;
    }

    private SmoltList(List<SmoltObject> items)
    {
        Items = items;
    }

    /// <summary>A list that takes the given items as its own, without copying: nothing else may keep them.</summary>
    internal static SmoltList Owning(List<SmoltObject> items) => new(items);

    /// <summary>A .NET list used in place, through a view that converts its items.</summary>
    internal SmoltList(IList<SmoltObject> view, object host)
    {
        Items = view;
        Host = host;
    }

    /// <summary>The items: the list's own, or a converting view of the host's.</summary>
    public IList<SmoltObject> Items { get; }

    /// <summary>For a host's list: the .NET list itself; null for a script's own list.</summary>
    public object? Host { get; }

    public SmoltObject Count() => new(Items.Count);

    public SmoltObject At(SmoltObject index) => Items[CheckedIndex(index)];

    public void Set(SmoltObject index, SmoltObject value) => Items[CheckedIndex(index)] = value;

    public SmoltObject Remove(SmoltObject index)
    {
        int i = CheckedIndex(index);
        SmoltObject value = Items[i];
        Items.RemoveAt(i);
        return value;
    }

    /// <summary>Removes and returns the last item.</summary>
    public SmoltObject Pop()
    {
        if (Items.Count == 0)
            throw new RuntimeError("Can't pop from an empty list.") { Kind = ErrorKinds.Index };
        SmoltObject value = Items[^1];
        Items.RemoveAt(Items.Count - 1);
        return value;
    }

    public void Add(SmoltObject item) => Items.Add(item);

    /// <summary>A whole index into the items; a negative one counts from the end, so -1 is the last.</summary>
    internal int CheckedIndex(SmoltObject index)
    {
        double value = index.GetNumber();
        double from = value < 0 ? value + Items.Count : value;
        if (from < 0 || from >= Items.Count || !index.IsWhole)
            throw new RuntimeError($"List index {index} is out of range (count {Items.Count}).")
            {
                Kind = ErrorKinds.Index,
            };

        return (int)from;
    }

    public bool ContentEquals(SmoltList other) =>
        ReferenceEquals(this, other) || Items.SequenceEqual(other.Items);

    /// <summary>
    /// Prints as <c>[1, "two", nil]</c>: strings inside a list are quoted, and the list inside
    /// itself is <c>[...]</c>.
    /// </summary>
    public override string ToString() =>
        Nesting.Print(this, "[...]", () =>
            "[" + string.Join(", ", Items.Select(item => item.Repr())) + "]"
        );
}
