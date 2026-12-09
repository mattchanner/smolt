namespace Lox.Runtime;

/// <summary>A Lox set: unique values, kept in the order they were added.</summary>
public sealed class LoxSet
{
    // Values are unused: an ordered dictionary keeps insertion order, which makes printing predictable.
    private readonly OrderedDictionary<LoxObject, bool> items = new();

    public LoxSet()
    {
    }

    public LoxSet(IEnumerable<LoxObject> values)
    {
        foreach (LoxObject value in values)
            Add(value);
    }

    public IEnumerable<LoxObject> Items => items.Keys;

    public int Count => items.Count;

    /// <returns>True if the value was not already in the set.</returns>
    public bool Add(LoxObject value) => items.TryAdd(value, true);

    /// <returns>True if the value was in the set.</returns>
    public bool Remove(LoxObject value) => items.Remove(value);

    public bool Contains(LoxObject value) => items.ContainsKey(value);

    public void Clear() => items.Clear();

    public LoxSet Union(IEnumerable<LoxObject> other) => new(Items.Concat(other));

    public LoxSet Intersect(IEnumerable<LoxObject> other)
    {
        LoxSet them = new(other);
        return new LoxSet(Items.Where(them.Contains));
    }

    public LoxSet Difference(IEnumerable<LoxObject> other)
    {
        LoxSet them = new(other);
        return new LoxSet(Items.Where(item => !them.Contains(item)));
    }

    public LoxSet SymmetricDifference(IEnumerable<LoxObject> other)
    {
        LoxSet them = new(other);
        return new LoxSet(Items.Where(item => !them.Contains(item)).Concat(them.Items.Where(item => !Contains(item))));
    }

    public bool IsSubsetOf(IEnumerable<LoxObject> other)
    {
        LoxSet them = new(other);
        return Items.All(them.Contains);
    }

    public bool ContentEquals(LoxSet other) =>
        ReferenceEquals(this, other) || Count == other.Count && Items.All(other.Contains);

    public override string ToString() => "Set {" + string.Join(", ", Items.Select(i => i.Repr())) + "}";
}
