namespace Smolt.Runtime;

/// <summary>A Smolt map from keys to values, kept in the order keys were first added.</summary>
public sealed class SmoltMap
{
    private readonly OrderedDictionary<SmoltObject, SmoltObject> entries = new();

    public IEnumerable<KeyValuePair<SmoltObject, SmoltObject>> Entries => entries;

    public IEnumerable<SmoltObject> Keys => entries.Keys;

    public IEnumerable<SmoltObject> Values => entries.Values;

    public int Count => entries.Count;

    /// <summary>The value for a key, or <paramref name="missing"/> if there is none.</summary>
    public SmoltObject Get(SmoltObject key, SmoltObject? missing = null) =>
        entries.TryGetValue(key, out SmoltObject? value) ? value : missing ?? SmoltObject.Nil;

    public void Set(SmoltObject key, SmoltObject value) => entries[key] = value;

    public bool Has(SmoltObject key) => entries.ContainsKey(key);

    /// <returns>The removed value, or nil if the key wasn't there.</returns>
    public SmoltObject Remove(SmoltObject key) => entries.Remove(key, out SmoltObject? value) ? value : SmoltObject.Nil;

    public void Clear() => entries.Clear();

    public bool ContentEquals(SmoltMap other) =>
        ReferenceEquals(this, other)
        || Count == other.Count && entries.All(e => other.entries.TryGetValue(e.Key, out SmoltObject? value) && value == e.Value);

    public override string ToString() =>
        "Map {" + string.Join(", ", entries.Select(e => $"{e.Key.Repr()}: {e.Value.Repr()}")) + "}";
}
