namespace Smolt.Runtime;

/// <summary>A Smolt set: unique values, kept in the order they were added.</summary>
public sealed class SmoltSet
{
    // Values are unused: an ordered dictionary keeps insertion order, which makes printing predictable.
    private readonly OrderedDictionary<SmoltObject, bool> items = new();

    public SmoltSet() { }

    public SmoltSet(IEnumerable<SmoltObject> values)
    {
        foreach (SmoltObject value in values)
            Add(value);
    }

    public IEnumerable<SmoltObject> Items => items.Keys;

    public int Count => items.Count;

    /// <returns>True if the value was not already in the set.</returns>
    public bool Add(SmoltObject value) => items.TryAdd(value, true);

    /// <returns>True if the value was in the set.</returns>
    public bool Remove(SmoltObject value) => items.Remove(value);

    public bool Contains(SmoltObject value) => items.ContainsKey(value);

    public void Clear() => items.Clear();

    public SmoltSet Union(IEnumerable<SmoltObject> other) => new(Items.Concat(other));

    public SmoltSet Intersect(IEnumerable<SmoltObject> other)
    {
        SmoltSet them = new(other);
        return new SmoltSet(Items.Where(them.Contains));
    }

    public SmoltSet Difference(IEnumerable<SmoltObject> other)
    {
        SmoltSet them = new(other);
        return new SmoltSet(Items.Where(item => !them.Contains(item)));
    }

    public SmoltSet SymmetricDifference(IEnumerable<SmoltObject> other)
    {
        SmoltSet them = new(other);
        return new SmoltSet(
            Items
                .Where(item => !them.Contains(item))
                .Concat(them.Items.Where(item => !Contains(item)))
        );
    }

    public bool IsSubsetOf(IEnumerable<SmoltObject> other)
    {
        SmoltSet them = new(other);
        return Items.All(them.Contains);
    }

    public bool ContentEquals(SmoltSet other) =>
        ReferenceEquals(this, other) || Count == other.Count && Items.All(other.Contains);

    /// <summary>Prints as <c>Set {1, 2}</c>, and the set inside itself as <c>Set {...}</c>.</summary>
    public override string ToString() =>
        Nesting.Print(this, "Set {...}", () =>
            "Set {" + string.Join(", ", Items.Select(i => i.Repr())) + "}"
        );
}
