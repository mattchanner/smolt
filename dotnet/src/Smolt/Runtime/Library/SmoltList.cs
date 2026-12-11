namespace Smolt.Runtime;

public class SmoltList
{
    public SmoltList(IEnumerable<SmoltObject> items)
    {
        Items = new List<SmoltObject>(items);
    }

    public SmoltList(SmoltList first, SmoltList second)
    {
        Items = new List<SmoltObject>(first.Items.Count + second.Items.Count);
        Items.AddRange(first.Items);
        Items.AddRange(second.Items);
    }

    public SmoltList(SmoltList first, params SmoltObject[] rest)
    {
        Items = new List<SmoltObject>(first.Items.Count + rest.Length);
        Items.AddRange(first.Items);
        Items.AddRange(rest);
    }

    public List<SmoltObject> Items { get; }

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

    public void Add(SmoltObject item) => Items.Add(item);

    /// <summary>A whole index into the items; a negative one counts from the end, so -1 is the last.</summary>
    internal int CheckedIndex(SmoltObject index)
    {
        double value = index.GetNumber();
        double from = value < 0 ? value + Items.Count : value;
        if (from < 0 || from >= Items.Count || value != Math.Floor(value))
            throw new RuntimeError($"List index {index} is out of range (count {Items.Count}).");

        return (int)from;
    }

    public bool ContentEquals(SmoltList other) =>
        ReferenceEquals(this, other) || Items.SequenceEqual(other.Items);

    /// <summary>Prints as <c>[1, "two", nil]</c>: strings inside a list are quoted.</summary>
    public override string ToString() => "[" + string.Join(", ", Items.Select(item => item.Repr())) + "]";
}
