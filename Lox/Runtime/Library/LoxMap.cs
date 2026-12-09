namespace Lox.Runtime;

/// <summary>A Lox map from keys to values, kept in the order keys were first added.</summary>
public sealed class LoxMap
{
    private readonly OrderedDictionary<LoxObject, LoxObject> entries = new();

    public IEnumerable<KeyValuePair<LoxObject, LoxObject>> Entries => entries;

    public IEnumerable<LoxObject> Keys => entries.Keys;

    public IEnumerable<LoxObject> Values => entries.Values;

    public int Count => entries.Count;

    /// <summary>The value for a key, or <paramref name="missing"/> if there is none.</summary>
    public LoxObject Get(LoxObject key, LoxObject? missing = null) =>
        entries.TryGetValue(key, out LoxObject? value) ? value : missing ?? LoxObject.Nil;

    public void Set(LoxObject key, LoxObject value) => entries[key] = value;

    public bool Has(LoxObject key) => entries.ContainsKey(key);

    /// <returns>The removed value, or nil if the key wasn't there.</returns>
    public LoxObject Remove(LoxObject key) => entries.Remove(key, out LoxObject? value) ? value : LoxObject.Nil;

    public void Clear() => entries.Clear();

    public bool ContentEquals(LoxMap other) =>
        ReferenceEquals(this, other)
        || Count == other.Count && entries.All(e => other.entries.TryGetValue(e.Key, out LoxObject? value) && value == e.Value);

    public override string ToString() =>
        "Map {" + string.Join(", ", entries.Select(e => $"{e.Key.Repr()}: {e.Value.Repr()}")) + "}";
}
