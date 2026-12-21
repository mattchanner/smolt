using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using Smolt.StandardLibrary;

namespace Smolt.Runtime;

/// <summary>
/// Converts between Smolt values and the plain .NET values module functions take and return.
/// Lists and maps go in as live views of the script's own (<see cref="ScriptList"/>,
/// <see cref="ScriptMap"/>), and come back out as the same value; other values the module
/// can't use, such as a function or an instance, go in as a <see cref="ScriptValue"/> handle.
/// A writable .NET list or string-keyed dictionary comes in used in place (<see cref="HostCollections"/>),
/// and goes back to a parameter of its own type as itself.
/// </summary>
internal static partial class Interop
{
    private static readonly ConcurrentDictionary<Type, Func<object, SmoltObject>> Converters =
        new();

    /// <summary>
    /// A Smolt value as a .NET value of a type: a parameter's or a property's. A RuntimeError if
    /// it can't be: "Order expects a list of Line for lines, but lines[1] is a string."
    /// </summary>
    /// <param name="acceptsNull">Whether nil may go in as null.</param>
    /// <param name="function">Who expects it: a function's or a type's name.</param>
    /// <param name="what">The parameter's or property's name.</param>
    /// <param name="interpreter">The script's, so a function can become a delegate; none when null.</param>
    public static object? ToClr(
        SmoltObject value,
        Type type,
        bool acceptsNull,
        string function,
        string what,
        Interpreter? interpreter = null
    )
    {
        if (value.IsNil)
        {
            return acceptsNull
                ? null
                : throw new RuntimeError(
                    $"{function} expects {Describe(type)} for {what} but got nil."
                );
        }

        Type target = Nullable.GetUnderlyingType(type) ?? type;
        try
        {
            object? converted = Convert(value, target, what, interpreter);
            return converted
                ?? throw new RuntimeError(
                    $"{function} expects {Describe(type)} for {what} but got {value.Described}."
                )
                {
                    Kind = ErrorKinds.Type,
                };
        }
        catch (ItemMismatch mismatch)
        {
            throw new RuntimeError(
                $"{function} expects {Describe(type)} for {what}, but {mismatch.Message}"
            );
        }
    }

    /// <summary>Whether a property takes null: a nullable value type, or a reference type not declared non-null.</summary>
    public static bool AcceptsNull(PropertyInfo property)
    {
        Type type = property.PropertyType;
        if (type.IsValueType)
            return Nullable.GetUnderlyingType(type) != null;

        // A context of its own: NullabilityInfoContext isn't safe to share between threads.
        return new NullabilityInfoContext().Create(property).WriteState != NullabilityState.NotNull;
    }

    /// <summary>A Smolt value as a .NET value of a type the host asked for.</summary>
    /// <param name="what">How a message names the value: "'total'".</param>
    /// <exception cref="InvalidCastException">The value isn't of that type.</exception>
    public static object? To(
        SmoltObject value,
        Type type,
        string what,
        Interpreter? interpreter = null
    )
    {
        if (value.IsNil)
        {
            return !type.IsValueType || Nullable.GetUnderlyingType(type) != null
                ? null
                : throw new InvalidCastException($"{what} is nil, not {Describe(type)}.");
        }

        try
        {
            return Convert(value, Nullable.GetUnderlyingType(type) ?? type, what, interpreter)
                ?? throw new InvalidCastException(
                    $"{what} is {(value.IsCallable ? "a function" : "a " + value.TypeName)}, not {Describe(type)}."
                );
        }
        catch (ItemMismatch mismatch)
        {
            throw new InvalidCastException($"{what} isn't {Describe(type)}: {mismatch.Message}");
        }
        catch (RuntimeError e)
        {
            throw new InvalidCastException(e.Message);
        }
    }

    /// <summary>Null when the value isn't of the type.</summary>
    private static object? Convert(
        SmoltObject value,
        Type target,
        string what,
        Interpreter? interpreter = null
    )
    {
        if (interpreter != null && value.IsCallable && ScriptCallback.IsDelegate(target))
            return ScriptCallback.For(target, interpreter, value);

        if (target == typeof(object))
            return ToObject(value);

        if (value.IsNumber)
            return Number(value, target, what);

        if (value.AsString() is { } text)
        {
            if (target.IsEnum)
                return EnumByName(target, text)
                    ?? throw new RuntimeError(
                        $"'{text}' isn't a {target.Name}: it is one of {string.Join(", ", Enum.GetNames(target))}."
                    );

            return target == typeof(string) ? text : null;
        }

        if (value.AsEnum() is { } member)
            return target.IsInstanceOfType(member) ? member : null;

        // A script's enum member reads as its name or its value; anything else takes it as a ScriptValue.
        if (value.AsScriptEnumMember() is { } scriptMember)
        {
            if (target == typeof(string))
                return scriptMember.Name;
            if (target == typeof(long))
                return scriptMember.Value;
            if (target == typeof(int))
                return scriptMember.Value is >= int.MinValue and <= int.MaxValue
                    ? (int)scriptMember.Value
                    : throw new RuntimeError(
                        $"{scriptMember.Enum.Name}.{scriptMember.Name} is {scriptMember.Value}, too large for an int."
                    );
        }

        if (value.AsBool() is { } flag)
            return target == typeof(bool) ? flag : null;

        if (value.AsList() is { } list)
        {
            if (list.Host != null && target.IsInstanceOfType(list.Host))
                return list.Host;
            if (target.IsAssignableFrom(typeof(ScriptList)))
                return new ScriptList(value, list);
            return HostCollections.ItemTypeOfList(target) is { } itemType
                ? CopyList(list, target, itemType, what, interpreter)
                : null;
        }

        if (value.AsMap() is { } map)
        {
            if (map.Host != null && target.IsInstanceOfType(map.Host))
                return map.Host;
            if (target.IsAssignableFrom(typeof(ScriptMap)))
                return new ScriptMap(value, map);
            if (HostCollections.ValueTypeOfMap(target) is { } valueType)
                return CopyMap(map, valueType, what, interpreter);
            return IsBuildable(target)
                ? Build(ValuesOf(map), target, what, interpreter, strict: true)
                : null;
        }

        if (value.AsNative() is { } native)
        {
            if (native.Value is Date date && Dates.To(date, target) is { } moment)
                return moment;
            return target.IsInstanceOfType(native.Value) ? native.Value : null;
        }

        if (value.AsSmoltInstance() is { } instance && IsBuildable(target))
            return Build(ValuesOf(instance), target, what, interpreter, strict: false);

        return target.IsAssignableFrom(typeof(ScriptValue)) ? new ScriptValue(value) : null;
    }

    /// <summary>
    /// A script's list copied into a new .NET collection the target type takes (a List&lt;T&gt; or
    /// a T[]), each item converted as an argument is.
    /// </summary>
    private static object CopyList(
        SmoltList list,
        Type target,
        Type itemType,
        string what,
        Interpreter? interpreter
    )
    {
        using Nesting level = Nesting.Enter(ToDotNet);
        what = what.Trim('\''); // A host's "'names'" names items names[1].
        IList<SmoltObject> items = list.Items;
        if (target.IsArray)
        {
            Array array = Array.CreateInstance(itemType, items.Count);
            for (int i = 0; i < items.Count; i++)
                array.SetValue(ItemOf(items[i], itemType, $"{what}[{i}]", interpreter), i);
            return array;
        }

        IList copy = (IList)
            Activator.CreateInstance(typeof(List<>).MakeGenericType(itemType), items.Count)!;
        for (int i = 0; i < items.Count; i++)
            copy.Add(ItemOf(items[i], itemType, $"{what}[{i}]", interpreter));
        return copy;
    }

    /// <summary>A script's map copied into a new Dictionary&lt;string, T&gt;, each value converted as an argument is.</summary>
    private static object CopyMap(
        SmoltMap map,
        Type valueType,
        string what,
        Interpreter? interpreter
    )
    {
        using Nesting level = Nesting.Enter(ToDotNet);
        what = what.Trim('\'');
        IDictionary copy = (IDictionary)
            Activator.CreateInstance(
                typeof(Dictionary<,>).MakeGenericType(typeof(string), valueType)
            )!;
        foreach ((SmoltObject key, SmoltObject item) in map.Entries)
        {
            string name = key.AsString()
                ?? throw new ItemMismatch(
                    $"{what} has the key {key.Repr()}, which isn't a string."
                );
            copy[name] = ItemOf(item, valueType, $"{what}[{key.Repr()}]", interpreter);
        }

        return copy;
    }

    /// <summary>One item of a collection being copied; an <see cref="ItemMismatch"/> naming it when it doesn't fit.</summary>
    private static object? ItemOf(
        SmoltObject item,
        Type type,
        string what,
        Interpreter? interpreter
    )
    {
        Type target = Nullable.GetUnderlyingType(type) ?? type;
        if (item.IsNil)
            return !type.IsValueType || target != type
                ? null
                : throw new ItemMismatch($"{what} is nil.");

        return Convert(item, target, what, interpreter)
            ?? throw new ItemMismatch($"{what} is {Article(item)}.");
    }

    /// <summary>How a message names a value's type: "a string", "an Order".</summary>
    private static string Article(SmoltObject value)
    {
        string name =
            value.AsNative() is { } native ? native.Type.Name
            : value.AsSmoltInstance() is { } instance ? instance.Class.Name
            : value.TypeName;
        return WithArticle(name);
    }

    /// <summary>A type's name after "a" or "an": "a Line", "an Order".</summary>
    private static string WithArticle(string name) =>
        ("aeiouAEIOU".Contains(name[0]) ? "an " : "a ") + name;

    /// <summary>
    /// An item of a collection that doesn't fit the collection's item type, said of the item:
    /// "lines[1] is a string." The conversion that started the copy says what it wanted.
    /// </summary>
    private sealed class ItemMismatch(string message) : RuntimeError(message);

    /// <summary>
    /// A value going into a host's collection of items of a type: converted as an argument is, or
    /// a RuntimeError saying what the collection takes.
    /// </summary>
    /// <param name="what">"item" for a list, "value" for a dictionary.</param>
    public static object? Item(SmoltObject value, Type type, string what)
    {
        Type target = Nullable.GetUnderlyingType(type) ?? type;
        if (value.IsNil)
        {
            return !type.IsValueType || target != type
                ? null
                : throw new RuntimeError($"The {what} must be {Describe(type)}, not nil.");
        }

        try
        {
            return Convert(value, target, what)
                ?? throw new RuntimeError(
                    $"The {what} must be {Describe(type)}, not {value.Described}."
                );
        }
        catch (ItemMismatch mismatch)
        {
            throw new RuntimeError($"The {what} must be {Describe(type)}, but {mismatch.Message}");
        }
    }

    /// <summary>A value as a module sees it when it asks for object.</summary>
    public static object? ToObject(SmoltObject value)
    {
        if (value.IsNil)
            return null;
        if (value.AsDecimal() is { } exact)
            return exact;
        if (value.AsBigInteger() is { } big)
            return big;
        if (value.AsNumber() is { } number)
            return number;
        if (value.AsString() is { } text)
            return text;
        if (value.AsBool() is { } flag)
            return flag;
        if (value.AsList() is { } list)
            return new ScriptList(value, list);
        if (value.AsMap() is { } map)
            return new ScriptMap(value, map);
        if (value.AsSet() is { } set)
        {
            using Nesting level = Nesting.Enter(ToDotNet);
            return set.Items.Select(ToObject).ToHashSet();
        }
        if (value.AsNative() is { } native)
            return native.Value;
        if (value.AsEnum() is { } member)
            return member;
        return new ScriptValue(value);
    }

    /// <summary>An exact number from the host: a double instead when the script works in doubles.</summary>
    internal static SmoltObject HostNumber(SmoltObject number) =>
        SmoltObject.DoublesOnly ? number.AsDoubleForm() : number;

    /// <summary>A .NET value as a Smolt value.</summary>
    public static SmoltObject FromClr(object? value) =>
        value switch
        {
            null => SmoltObject.Nil,
            SmoltObject smolt => smolt,
            ScriptValue handle => handle.Value,
            ScriptList list => list.Value,
            ScriptMap map => map.Value,
            string text => new SmoltObject(text),
            char c => new SmoltObject(c.ToString()),
            bool flag => SmoltObject.FromBool(flag),
            double number => new SmoltObject(number),
            float number => new SmoltObject((double)number),
            decimal number => HostNumber(new SmoltObject(number)),
            System.Numerics.BigInteger number => HostNumber(new SmoltObject(number)),
            int number => HostNumber(new SmoltObject(number)),
            long number => HostNumber(new SmoltObject(number)),
            short or byte or sbyte or ushort or uint or ulong => HostNumber(
                new SmoltObject(System.Convert.ToDecimal(value, CultureInfo.InvariantCulture))
            ),
            Enum e => new SmoltObject(e),
            DateTimeOffset or DateTime or DateOnly => Interop.FromClr(Dates.From(value)),
            _ => Converters.GetOrAdd(value.GetType(), ConverterFor)(value),
        };

    /// <summary>
    /// How a value of a type that isn't a plain value becomes a Smolt value, worked out once per
    /// type: a host collection used in place, a map, set or list copied, or a .NET object.
    /// </summary>
    private static Func<object, SmoltObject> ConverterFor(Type type)
    {
        if (ReflectionName(type) is { } reflection)
            return ReflectionConverter(type, reflection);

        // A function, not an object: as an object it would show its target and method.
        if (typeof(Delegate).IsAssignableFrom(type))
            return value => new SmoltObject(
                NativeModules.OfDelegate((Delegate)value).Bind(SmoltObject.Nil)
            );

        Func<object, SmoltObject> otherwise =
            typeof(IDictionary).IsAssignableFrom(type)
                ? value => new SmoltObject(MapOf((IDictionary)value))
            : typeof(IEnumerable<KeyValuePair<string, object?>>).IsAssignableFrom(type)
                ? value => new SmoltObject(MapOf((IEnumerable<KeyValuePair<string, object?>>)value))
            : typeof(IEnumerable<KeyValuePair<string, string>>).IsAssignableFrom(type)
                ? value => new SmoltObject(
                    MapOf(
                        ((IEnumerable<KeyValuePair<string, string>>)value).Select(p =>
                            KeyValuePair.Create(p.Key, (object?)p.Value)
                        )
                    )
                )
            : IsSet(type) ? value => new SmoltObject(SetOf((IEnumerable)value))
            : typeof(IEnumerable).IsAssignableFrom(type) && !HasMembersOfItsOwn(type)
                ? value => new SmoltObject(ListOf((IEnumerable)value))
            : NativeObjectOf(type);

        // A collection that can be changed is used in place; one that can't, at the time, is copied.
        return HostCollections.WrapperOf(type) is { } wrap
            ? value => wrap(value) ?? otherwise(value)
            : otherwise;
    }

    /// <summary>
    /// Whether an enumerable type is more than a sequence of items, such as HttpClient's
    /// headers: a public type with public methods of its own (not .NET's collections' or LINQ's,
    /// nor GetEnumerator). Such a value stays an object, so its methods can be called; a for loop
    /// goes through its items and toList() copies them.
    /// </summary>
    internal static bool HasMembersOfItsOwn(Type type) =>
        !type.IsArray
        && (type.IsPublic || type.IsNestedPublic)
        && !IsCollectionsNamespace(type.Namespace)
        && type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Any(m =>
                !m.IsSpecialName
                && m.Name != nameof(IEnumerable.GetEnumerator)
                && m.GetBaseDefinition().DeclaringType is { } declaring
                && declaring != typeof(object)
                && !IsCollectionsNamespace(declaring.Namespace)
            );

    /// <summary>The items of a .NET object that holds them, as Smolt values; null for any other value.</summary>
    internal static List<SmoltObject>? ItemsOf(SmoltObject value) =>
        value.AsNative()?.Value is IEnumerable items
            ? items.Cast<object?>().Select(FromClr).ToList()
            : null;

    private static bool IsCollectionsNamespace(string? name) =>
        name != null
        && (
            name == "System.Collections"
            || name.StartsWith("System.Collections.", StringComparison.Ordinal)
            || name == "System.Linq"
            || name.StartsWith("System.Linq.", StringComparison.Ordinal)
        );

    private static Func<object, SmoltObject> NativeObjectOf(Type type)
    {
        // Looked up at the first value, as the type's members may themselves convert values.
        NativeType? members = null;
        return value => new SmoltObject(
            new NativeObject(value, members ??= NativeModules.TypeOfObject(type))
        );
    }

    /// <summary>What a walk over a value going to .NET is doing, for <see cref="Nesting"/>.</summary>
    private const string ToDotNet = "pass to .NET";

    /// <summary>The same for a .NET value being copied into a script's list, set or map.</summary>
    private const string FromDotNet = "take from .NET";

    private static SmoltSet SetOf(IEnumerable items)
    {
        using Nesting level = Nesting.Enter(FromDotNet);
        return new SmoltSet(items.Cast<object?>().Select(FromClr).ToList());
    }

    private static SmoltList ListOf(IEnumerable items)
    {
        using Nesting level = Nesting.Enter(FromDotNet);
        return new SmoltList(items.Cast<object?>().Select(FromClr).ToList());
    }

    private static SmoltMap MapOf(IDictionary dictionary)
    {
        using Nesting level = Nesting.Enter(FromDotNet);
        SmoltMap map = new();
        foreach (DictionaryEntry entry in dictionary)
            map.Set(FromClr(entry.Key), FromClr(entry.Value));
        return map;
    }

    private static SmoltMap MapOf(IEnumerable<KeyValuePair<string, object?>> pairs)
    {
        using Nesting level = Nesting.Enter(FromDotNet);
        SmoltMap map = new();
        foreach ((string key, object? item) in pairs)
            map.Set(new SmoltObject(key), FromClr(item));
        return map;
    }

    /// <summary>
    /// The value of an enum a name gives, ignoring case, or for a flags enum names joined by commas
    /// ("Read, Write"); null when it gives none. A number written as text isn't a name.
    /// </summary>
    public static Enum? EnumByName(Type type, string name) =>
        name.Length > 0
        && !char.IsDigit(name.TrimStart()[0])
        && name.TrimStart()[0] != '-'
        && Enum.TryParse(type, name, ignoreCase: true, out object? value)
            ? (Enum)value!
            : null;

    private static bool IsSet(Type type) =>
        type.GetInterfaces()
            .Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ISet<>));

    /// <summary>
    /// A number as a .NET number type: a double or float rounds an exact number, a decimal takes it
    /// as it is (and a double as near as a decimal can), and the whole types need a whole number in
    /// their range. Null for a type that isn't a number.
    /// </summary>
    private static object? Number(SmoltObject value, Type target, string what)
    {
        if (target == typeof(double))
            return value.GetNumber();
        if (target == typeof(float))
            return (float)value.GetNumber();
        if (target == typeof(decimal))
        {
            if (value.AsDecimal() is { } exact)
                return exact;
            return AsDecimal(value.GetNumber())
                ?? throw new RuntimeError(
                    $"The {what} must be a number a decimal can hold, not {value}."
                );
        }

        if (target == typeof(System.Numerics.BigInteger))
            return value.AsBigInteger()
                ?? (
                    value.IsWhole && double.IsFinite(value.GetNumber())
                        ? new System.Numerics.BigInteger(value.GetNumber())
                        : throw new RuntimeError($"The {what} must be a whole number, not {value}.")
                );
        if (target == typeof(int))
            return (int)Whole(value, int.MinValue, int.MaxValue, what);
        if (target == typeof(long))
            return (long)Whole(value, long.MinValue, long.MaxValue, what);
        if (target == typeof(short))
            return (short)Whole(value, short.MinValue, short.MaxValue, what);
        if (target == typeof(byte))
            return (byte)Whole(value, byte.MinValue, byte.MaxValue, what);
        return null;
    }

    private static decimal Whole(SmoltObject value, decimal min, decimal max, string what)
    {
        decimal? whole = value.IsWhole ? value.AsDecimal() ?? AsDecimal(value.GetNumber()) : null;
        if (whole >= min && whole <= max)
            return whole.Value;
        throw value.IsWhole
            ? new RuntimeError(
                $"The {what} must be a whole number from {min} to {max}, not {value}."
            )
            : new RuntimeError($"The {what} must be a whole number, not {value}.");
    }

    /// <summary>
    /// A double as a decimal, or null if it is outside a decimal's range (or NaN). Through its
    /// shortest text, since a plain conversion keeps only 15 significant digits.
    /// </summary>
    private static decimal? AsDecimal(double number) =>
        Math.Abs(number) < 7.9e28
            ? decimal.Parse(
                number.ToString("R", CultureInfo.InvariantCulture),
                NumberStyles.Float,
                CultureInfo.InvariantCulture
            )
            : null;

    /// <summary>Whether a parameter takes null: as for a property, or a parameter whose default is null.</summary>
    public static bool AcceptsNull(ParameterInfo parameter)
    {
        Type type = parameter.ParameterType;
        if (type.IsValueType)
            return Nullable.GetUnderlyingType(type) != null;

        return new NullabilityInfoContext().Create(parameter).WriteState != NullabilityState.NotNull
            || parameter is { HasDefaultValue: true, DefaultValue: null };
    }

    /// <summary>How an error names what a parameter expects: "a number", "a list of Line".</summary>
    public static string Describe(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (Dates.Is(type))
            return "a Date";
        if (HostCollections.ItemTypeOfList(type) is { } item && item != typeof(object))
            return $"a list of {Plural(item)}";
        if (HostCollections.ValueTypeOfMap(type) is { } value && value != typeof(object))
            return $"a map of {Plural(value)}";
        return DescribeKind(type);
    }

    /// <summary>The items of a collection: "numbers", "strings", "Line".</summary>
    private static string Plural(Type type)
    {
        string single = Describe(type);
        string bare = single[(single.IndexOf(' ') + 1)..];
        return char.IsLower(bare[0]) && !bare.Contains(' ') ? bare + "s" : bare;
    }

    private static string DescribeKind(Type type) =>
        KindOf(type) switch
        {
            ResultKind.Number => "a number",
            ResultKind.String => "a string",
            ResultKind.Bool => "a boolean",
            ResultKind.List => "a list",
            ResultKind.Map => "a map",
            ResultKind.Set => "a set",
            _ => type == typeof(object) ? "a value" : WithArticle(type.Name),
        };

    /// <summary>The kind of Smolt value a .NET type becomes, for the editor.</summary>
    public static ResultKind KindOf(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(void))
            return ResultKind.Nil;
        if (type == typeof(string) || type == typeof(char))
            return ResultKind.String;
        if (type.IsEnum)
            return ResultKind.Unknown;
        if (type == typeof(bool))
            return ResultKind.Bool;
        if (
            type.IsPrimitive
            || type == typeof(decimal)
            || type == typeof(System.Numerics.BigInteger)
        )
            return ResultKind.Number;
        if (type == typeof(object))
            return ResultKind.Unknown;
        if (
            typeof(IDictionary).IsAssignableFrom(type)
            || type.IsAssignableFrom(typeof(ScriptMap))
            || typeof(IEnumerable<KeyValuePair<string, object?>>).IsAssignableFrom(type)
            || typeof(IEnumerable<KeyValuePair<string, string>>).IsAssignableFrom(type)
        )
            return ResultKind.Map;
        if (IsSet(type) || type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ISet<>))
            return ResultKind.Set;
        if (typeof(IEnumerable).IsAssignableFrom(type))
            return ResultKind.List;
        return ResultKind.Unknown;
    }
}

/// <summary>A Smolt value a module can hold and give back but not look into, such as a function.</summary>
public sealed class ScriptValue(SmoltObject value)
{
    internal SmoltObject Value { get; } = value;

    /// <summary>
    /// Whether the value can be called: a function, a method or a class (which makes an
    /// instance), but not an enum or a trait. A host can check a callback when it is given rather than when it is called.
    /// </summary>
    public bool IsCallable =>
        Value.AsCallable() switch
        {
            null or ScriptEnum or ScriptTrait => false,
            HostType type => !type.ClrType.IsEnum,
            _ => true,
        };

    /// <summary>The name type() gives the value: "function", "class", "instance", "enum" and so on.</summary>
    public string TypeName => Value.TypeName;

    public override string ToString() => Value.ToString();
}

/// <summary>A script's list as a module sees it: changes go straight to the script's list.</summary>
public sealed class ScriptList : IList<object?>, IReadOnlyList<object?>
{
    private readonly SmoltList list;

    internal ScriptList(SmoltObject value, SmoltList list)
    {
        Value = value;
        this.list = list;
    }

    internal SmoltObject Value { get; }

    public object? this[int index]
    {
        get => Interop.ToObject(list.Items[index]);
        set => list.Items[index] = Interop.FromClr(value);
    }

    public int Count => list.Items.Count;

    public bool IsReadOnly => false;

    public void Add(object? item) => list.Items.Add(Interop.FromClr(item));

    public void Clear() => list.Items.Clear();

    public bool Contains(object? item) => list.Items.Contains(Interop.FromClr(item));

    public void CopyTo(object?[] array, int arrayIndex)
    {
        foreach (object? item in this)
            array[arrayIndex++] = item;
    }

    public IEnumerator<object?> GetEnumerator() =>
        list.Items.Select(Interop.ToObject).GetEnumerator();

    public int IndexOf(object? item) => list.Items.IndexOf(Interop.FromClr(item));

    public void Insert(int index, object? item) => list.Items.Insert(index, Interop.FromClr(item));

    public bool Remove(object? item) => list.Items.Remove(Interop.FromClr(item));

    public void RemoveAt(int index) => list.Items.RemoveAt(index);

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override string ToString() => Value.ToString();
}

/// <summary>
/// A script's map as a module sees it, keyed by string: changes go straight to the script's
/// map. Reading it when it has a key that isn't a string is a RuntimeError.
/// </summary>
public sealed class ScriptMap : IDictionary<string, object?>, IReadOnlyDictionary<string, object?>
{
    private readonly SmoltMap map;

    internal ScriptMap(SmoltObject value, SmoltMap map)
    {
        Value = value;
        this.map = map;
    }

    internal SmoltObject Value { get; }

    public object? this[string key]
    {
        get =>
            TryGetValue(key, out object? value)
                ? value
                : throw new KeyNotFoundException($"The map has no key \"{key}\".");
        set => map.Set(new SmoltObject(key), Interop.FromClr(value));
    }

    public ICollection<string> Keys => map.Keys.Select(KeyOf).ToList();

    public ICollection<object?> Values => map.Values.Select(Interop.ToObject).ToList();

    IEnumerable<string> IReadOnlyDictionary<string, object?>.Keys => Keys;

    IEnumerable<object?> IReadOnlyDictionary<string, object?>.Values => Values;

    public int Count => map.Count;

    public bool IsReadOnly => false;

    public void Add(string key, object? value)
    {
        if (ContainsKey(key))
            throw new ArgumentException($"The map already has the key \"{key}\".");

        this[key] = value;
    }

    public void Add(KeyValuePair<string, object?> item) => Add(item.Key, item.Value);

    public void Clear() => map.Clear();

    public bool Contains(KeyValuePair<string, object?> item) =>
        TryGetValue(item.Key, out object? value) && Equals(value, item.Value);

    public bool ContainsKey(string key) => map.Has(new SmoltObject(key));

    public void CopyTo(KeyValuePair<string, object?>[] array, int arrayIndex)
    {
        foreach (KeyValuePair<string, object?> pair in this)
            array[arrayIndex++] = pair;
    }

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() =>
        map
            .Entries.Select(e => KeyValuePair.Create(KeyOf(e.Key), Interop.ToObject(e.Value)))
            .GetEnumerator();

    public bool Remove(string key)
    {
        bool had = ContainsKey(key);
        map.Remove(new SmoltObject(key));
        return had;
    }

    public bool Remove(KeyValuePair<string, object?> item) => Contains(item) && Remove(item.Key);

    public bool TryGetValue(string key, out object? value)
    {
        SmoltObject smoltKey = new(key);
        value = map.Has(smoltKey) ? Interop.ToObject(map.Get(smoltKey)) : null;
        return map.Has(smoltKey);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private static string KeyOf(SmoltObject key) =>
        key.AsString()
        ?? throw new RuntimeError(
            $"Expected a map with string keys but found the key {key.Repr()}."
        );

    public override string ToString() => Value.ToString();
}
