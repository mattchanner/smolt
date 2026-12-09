namespace Lox.Runtime;

public class LoxList
{
    public LoxList(IEnumerable<LoxObject> items)
    {
        Items = new List<LoxObject>(items);
    }

    public LoxList(LoxList first, LoxList second)
    {
        Items = new List<LoxObject>(first.Items.Count + second.Items.Count);
        Items.AddRange(first.Items);
        Items.AddRange(second.Items);
    }

    public LoxList(LoxList first, params LoxObject[] rest)
    {
        Items = new List<LoxObject>(first.Items.Count + rest.Length);
        Items.AddRange(first.Items);
        Items.AddRange(rest);
    }

    public List<LoxObject> Items { get; }

    public LoxObject Count() => new(Items.Count);

    public LoxObject At(LoxObject index) => Items[CheckedIndex(index)];

    public void Set(LoxObject index, LoxObject value) => Items[CheckedIndex(index)] = value;

    public LoxObject Remove(LoxObject index)
    {
        int i = CheckedIndex(index);
        LoxObject value = Items[i];
        Items.RemoveAt(i);
        return value;
    }

    public void Add(LoxObject item) => Items.Add(item);

    internal int CheckedIndex(LoxObject index)
    {
        double value = index.GetNumber();
        if (value < 0 || value >= Items.Count || value != Math.Floor(value))
            throw new RuntimeError($"List index {index} is out of range (count {Items.Count}).");

        return (int)value;
    }

    public bool ContentEquals(LoxList other) =>
        ReferenceEquals(this, other) || Items.SequenceEqual(other.Items);

    /// <summary>Prints as <c>[1, "two", nil]</c>: strings inside a list are quoted.</summary>
    public override string ToString() => "[" + string.Join(", ", Items.Select(item => item.Repr())) + "]";
}
