using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;

namespace Smolt.Runtime;

/// <summary>
/// Lists and dictionaries the host gives a script, or a .NET method returns, used in place rather
/// than copied when they can be changed: a List&lt;T&gt; or other IList&lt;T&gt; that isn't read-only
/// or an array becomes a list, and an IDictionary&lt;string, T&gt; that isn't read-only a map.
/// </summary>
internal static class HostCollections
{
    // For each .NET type: how to wrap one, or null when it is copied instead.
    private static readonly ConcurrentDictionary<Type, Func<object, SmoltObject?>?> Wrappers = new();

    /// <summary>The collection as a Smolt list or map used in place; null when it isn't one to wrap.</summary>
    public static SmoltObject? Wrap(object value) =>
        Wrappers.GetOrAdd(value.GetType(), WrapperFor) is { } wrap ? wrap(value) : null;

    private static readonly Type[] ListTypes =
        [typeof(List<>), typeof(IList<>), typeof(ICollection<>), typeof(IEnumerable<>), typeof(IReadOnlyList<>), typeof(IReadOnlyCollection<>)];

    private static readonly Type[] MapTypes = [typeof(Dictionary<,>), typeof(IDictionary<,>), typeof(IReadOnlyDictionary<,>)];

    /// <summary>
    /// The item type of a collection type a script's list is copied into: a T[], List&lt;T&gt; or
    /// an interface a List&lt;T&gt; has (IList, ICollection, IEnumerable, IReadOnlyList,
    /// IReadOnlyCollection). Null for any other type.
    /// </summary>
    public static Type? ItemTypeOfList(Type type) =>
        type.IsArray ? (type.GetArrayRank() == 1 ? type.GetElementType() : null)
        : type.IsGenericType && ListTypes.Contains(type.GetGenericTypeDefinition()) ? type.GetGenericArguments()[0]
        : null;

    /// <summary>
    /// The value type of a dictionary type a script's map is copied into: Dictionary&lt;string, T&gt;,
    /// IDictionary&lt;string, T&gt; or IReadOnlyDictionary&lt;string, T&gt;. Null for any other type.
    /// </summary>
    public static Type? ValueTypeOfMap(Type type) =>
        type.IsGenericType && MapTypes.Contains(type.GetGenericTypeDefinition()) && type.GetGenericArguments() is [{ } key, { } value] && key == typeof(string)
            ? value
            : null;

    private static Func<object, SmoltObject?>? WrapperFor(Type type)
    {
        if (type.IsArray)
            return null;

        if (Generic(type, typeof(IDictionary<,>)) is [{ } key, { } value] && key == typeof(string))
            return Factory(nameof(WrapMap), value);

        if (Generic(type, typeof(IList<>)) is [{ } item])
            return Factory(nameof(WrapList), item);

        return null;
    }

    private static Type[]? Generic(Type type, Type definition) =>
        (type.IsGenericType && type.GetGenericTypeDefinition() == definition ? type : null)
        ?.GetGenericArguments()
        ?? type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == definition)?.GetGenericArguments();

    private static Func<object, SmoltObject?> Factory(string method, Type argument) =>
        typeof(HostCollections).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(argument)
            .CreateDelegate<Func<object, SmoltObject?>>();

    private static SmoltObject? WrapList<T>(object value) =>
        value is IList<T> { IsReadOnly: false } list ? new SmoltObject(new SmoltList(new HostList<T>(list), list)) : null;

    private static SmoltObject? WrapMap<T>(object value) =>
        value is IDictionary<string, T> { IsReadOnly: false } dictionary ? new SmoltObject(new SmoltMap(new HostEntries<T>(dictionary))) : null;
}

/// <summary>A .NET list as a Smolt list's items, converting each item as it is read or written.</summary>
internal sealed class HostList<T>(IList<T> list) : IList<SmoltObject>
{
    public SmoltObject this[int index]
    {
        get => Interop.FromClr(list[index]);
        set => list[index] = In(value);
    }

    public int Count => list.Count;

    public bool IsReadOnly => false;

    public void Add(SmoltObject item) => list.Add(In(item));

    public void Clear() => list.Clear();

    public bool Contains(SmoltObject item) => IndexOf(item) >= 0;

    public void CopyTo(SmoltObject[] array, int arrayIndex)
    {
        foreach (SmoltObject item in this)
            array[arrayIndex++] = item;
    }

    public IEnumerator<SmoltObject> GetEnumerator()
    {
        for (int i = 0; i < list.Count; i++)
            yield return Interop.FromClr(list[i]);
    }

    public int IndexOf(SmoltObject item)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (Interop.FromClr(list[i]) == item)
                return i;
        }

        return -1;
    }

    public void Insert(int index, SmoltObject item) => list.Insert(index, In(item));

    public bool Remove(SmoltObject item)
    {
        int index = IndexOf(item);
        if (index < 0)
            return false;

        list.RemoveAt(index);
        return true;
    }

    public void RemoveAt(int index) => list.RemoveAt(index);

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private static T In(SmoltObject value) => (T)Interop.Item(value, typeof(T), "item")!;
}
