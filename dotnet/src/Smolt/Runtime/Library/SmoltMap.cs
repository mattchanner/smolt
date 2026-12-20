namespace Smolt.Runtime;

/// <summary>
/// A Smolt map from keys to values, kept in the order keys were first added; or a .NET dictionary
/// with string keys the host gave, used in place, so changes reach the host's dictionary.
/// </summary>
public sealed class SmoltMap
{
    private readonly OrderedDictionary<SmoltObject, SmoltObject>? entries;
    private readonly HostEntries? host;

    public SmoltMap()
    {
        entries = new OrderedDictionary<SmoltObject, SmoltObject>();
    }

    /// <summary>An empty map with room for this many entries.</summary>
    internal SmoltMap(int capacity)
    {
        entries = new OrderedDictionary<SmoltObject, SmoltObject>(capacity);
    }

    /// <summary>A .NET dictionary used in place.</summary>
    internal SmoltMap(HostEntries host)
    {
        this.host = host;
    }

    /// <summary>For a host's dictionary: the .NET dictionary itself; null for a script's own map.</summary>
    public object? Host => host?.Source;

    public IEnumerable<KeyValuePair<SmoltObject, SmoltObject>> Entries => entries ?? host!.Entries;

    public IEnumerable<SmoltObject> Keys => entries?.Keys ?? host!.Entries.Select(e => e.Key);

    public IEnumerable<SmoltObject> Values => entries?.Values ?? host!.Entries.Select(e => e.Value);

    public int Count => entries?.Count ?? host!.Count;

    /// <summary>The value for a key, or <paramref name="missing"/> if there is none.</summary>
    public SmoltObject Get(SmoltObject key, SmoltObject? missing = null)
    {
        if (entries != null)
            return entries.TryGetValue(key, out SmoltObject value)
                ? value
                : missing ?? SmoltObject.Nil;

        return key.AsString() is { } name && host!.TryGet(name, out SmoltObject found)
            ? found
            : missing ?? SmoltObject.Nil;
    }

    public void Set(SmoltObject key, SmoltObject value)
    {
        if (entries != null)
            entries[key] = value;
        else
            host!.Set(
                key.AsString()
                    ?? throw new RuntimeError(
                        $"The keys of this map must be strings, not {key.Described}."
                    ),
                value
            );
    }

    public bool Has(SmoltObject key) =>
        entries?.ContainsKey(key) ?? (key.AsString() is { } name && host!.TryGet(name, out _));

    /// <returns>The removed value, or nil if the key wasn't there.</returns>
    public SmoltObject Remove(SmoltObject key)
    {
        if (entries != null)
            return entries.Remove(key, out SmoltObject value) ? value : SmoltObject.Nil;

        return key.AsString() is { } name && host!.Remove(name, out SmoltObject removed)
            ? removed
            : SmoltObject.Nil;
    }

    public void Clear()
    {
        if (entries != null)
            entries.Clear();
        else
            host!.Clear();
    }

    /// <summary>A copy of a script's own map's entries, for a snapshot; null for a host's dictionary, which is the host's to keep.</summary>
    internal KeyValuePair<SmoltObject, SmoltObject>[]? CopyEntries() =>
        entries == null ? null : [.. entries];

    /// <summary>Puts a script's own map's entries back as a snapshot copied them, unless they are still the same.</summary>
    internal void PutBack(KeyValuePair<SmoltObject, SmoltObject>[] copied)
    {
        if (entries!.Count == copied.Length)
        {
            bool same = true;
            for (int i = 0; i < copied.Length && same; i++)
            {
                KeyValuePair<SmoltObject, SmoltObject> entry = entries.GetAt(i);
                same = entry.Key.IsSameAs(copied[i].Key) && entry.Value.IsSameAs(copied[i].Value);
            }

            if (same)
                return;
        }

        entries.Clear();
        foreach ((SmoltObject key, SmoltObject value) in copied)
            entries.Add(key, value);
    }

    public bool ContentEquals(SmoltMap other) =>
        ReferenceEquals(this, other)
        || Count == other.Count
            && Entries.All(e => other.Has(e.Key) && other.Get(e.Key) == e.Value);

    /// <summary>Prints as <c>Map {"a": 1}</c>, and the map inside itself as <c>Map {...}</c>.</summary>
    public override string ToString() =>
        Nesting.Print(this, "Map {...}", () =>
            "Map {"
            + string.Join(", ", Entries.Select(e => $"{e.Key.Repr()}: {e.Value.Repr()}"))
            + "}"
        );
}

/// <summary>A .NET dictionary with string keys as a map sees it, converting values in and out.</summary>
internal abstract class HostEntries
{
    public abstract object Source { get; }

    public abstract int Count { get; }

    public abstract IEnumerable<KeyValuePair<SmoltObject, SmoltObject>> Entries { get; }

    public abstract bool TryGet(string key, out SmoltObject value);

    public abstract void Set(string key, SmoltObject value);

    public abstract bool Remove(string key, out SmoltObject value);

    public abstract void Clear();
}

internal sealed class HostEntries<T>(IDictionary<string, T> dictionary) : HostEntries
{
    public override object Source => dictionary;

    public override int Count => dictionary.Count;

    public override IEnumerable<KeyValuePair<SmoltObject, SmoltObject>> Entries =>
        dictionary.Select(p =>
            KeyValuePair.Create(new SmoltObject(p.Key), Interop.FromClr(p.Value))
        );

    public override bool TryGet(string key, out SmoltObject value)
    {
        bool found = dictionary.TryGetValue(key, out T? item);
        value = found ? Interop.FromClr(item) : SmoltObject.Nil;
        return found;
    }

    public override void Set(string key, SmoltObject value) =>
        dictionary[key] = (T)Interop.Item(value, typeof(T), "value")!;

    public override bool Remove(string key, out SmoltObject value)
    {
        bool found = TryGet(key, out value);
        return found && dictionary.Remove(key);
    }

    public override void Clear() => dictionary.Clear();
}
