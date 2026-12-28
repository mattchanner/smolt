using System.Globalization;

namespace Smolt.Runtime;

/// <summary>
/// A Smolt runtime value: a type tag plus either a number or a reference.
/// Instances are immutable and freely shared (between variables, AST literals
/// and lists), so operators always return new values.
/// Type errors are thrown as <see cref="RuntimeError"/>s without a token; the
/// interpreter attaches the location.
/// </summary>
/// <remarks>
/// A number is exact (a decimal) or a double; see SmoltObject.Numbers.cs.
/// </remarks>
public readonly partial struct SmoltObject : IEquatable<SmoltObject>
{
    public static readonly SmoltObject Nil = new(SmoltType.Nil, 0, null);
    public static readonly SmoltObject True = new(SmoltType.Bool, 1, null);
    public static readonly SmoltObject False = new(SmoltType.Bool, 0, null);

    private readonly double number;
    private readonly object? reference;

    /// <summary>The string, list, function or other object the value holds; null for nil, a bool or a number held as a double.</summary>
    internal object? Reference => reference;

    private SmoltObject(SmoltType type, double number, object? reference)
    {
        SmoltType = type;
        this.number = number;
        this.reference = reference;
    }

    public SmoltObject(string str)
        : this(SmoltType.Str, 0, str) { }

    public SmoltObject(SmoltList list)
        : this(SmoltType.List, 0, list) { }

    public SmoltObject(List<SmoltObject> list)
        : this(SmoltType.List, 0, new SmoltList(list)) { }

    public SmoltObject(SmoltSet set)
        : this(SmoltType.Set, 0, set) { }

    public SmoltObject(SmoltMap map)
        : this(SmoltType.Map, 0, map) { }

    public SmoltObject(SmoltModule module)
        : this(SmoltType.Module, 0, module) { }

    public SmoltObject(SmoltInstance instance)
        : this(SmoltType.Instance, 0, instance) { }

    public SmoltObject(NativeObject native)
        : this(SmoltType.Native, 0, native) { }

    public SmoltObject(SmoltClass @class)
        : this(SmoltType.Class, 0, @class) { }

    public SmoltObject(HostType type)
        : this(SmoltType.Class, 0, type) { }

    public SmoltObject(Enum value)
        : this(SmoltType.Enum, 0, value) { }

    public SmoltObject(ScriptEnum @enum)
        : this(SmoltType.Class, 0, @enum) { }

    public SmoltObject(ScriptTrait trait)
        : this(SmoltType.Class, 0, trait) { }

    public SmoltObject(ScriptEnumMember member)
        : this(SmoltType.Enum, 0, member) { }

    public SmoltObject(ISmoltCallable callable)
        : this(SmoltType.Callable, 0, callable) { }

    public static SmoltObject FromBool(bool value) => value ? True : False;

    public SmoltType SmoltType { get; }

    public bool IsClass => SmoltType == SmoltType.Class;
    public bool IsNumber => SmoltType == SmoltType.Num;
    public bool IsStr => SmoltType == SmoltType.Str;
    public bool IsNil => SmoltType == SmoltType.Nil;
    public bool IsBool => SmoltType == SmoltType.Bool;
    public bool IsList => SmoltType == SmoltType.List;
    public bool IsSet => SmoltType == SmoltType.Set;
    public bool IsMap => SmoltType == SmoltType.Map;
    public bool IsCallable => SmoltType is SmoltType.Callable or SmoltType.Class;
    public bool IsInstance => SmoltType == SmoltType.Instance;
    public bool IsNative => SmoltType == SmoltType.Native;

    public string? AsString() => reference as string;

    public string GetString() => reference as string ?? throw TypeError("a string");

    public bool? AsBool() => IsBool ? number != 0 : null;

    public bool GetBool() => IsBool ? number != 0 : throw TypeError("a boolean");

    public ISmoltCallable? AsCallable() => reference as ISmoltCallable;

    public ISmoltCallable GetCallable() => AsCallable() ?? throw TypeError("callable");

    public SmoltInstance? AsSmoltInstance() => reference as SmoltInstance;

    public SmoltInstance GetSmoltInstance() => AsSmoltInstance() ?? throw TypeError("an instance");

    public SmoltClass? AsClass() => reference as SmoltClass;

    public SmoltClass GetClass() => AsClass() ?? throw TypeError("a class");

    /// <summary>A .NET type the host added, which is a class to scripts.</summary>
    public HostType? AsHostType() => reference as HostType;

    /// <summary>A value of a .NET enum.</summary>
    public Enum? AsEnum() => reference as Enum;

    /// <summary>An enum a script declared, which is a class to scripts.</summary>
    public ScriptEnum? AsScriptEnum() => reference as ScriptEnum;

    public ScriptTrait? AsTrait() => reference as ScriptTrait;

    /// <summary>A member of an enum a script declared.</summary>
    public ScriptEnumMember? AsScriptEnumMember() => reference as ScriptEnumMember;

    /// <summary>For an enum value, a script's or a .NET one: the enum's name, as "Status".</summary>
    public string? EnumTypeName =>
        reference switch
        {
            ScriptEnumMember member => member.Enum.Name,
            Enum value => value.GetType().Name,
            _ => null,
        };

    public SmoltList? AsList() => reference as SmoltList;

    public SmoltList GetList() => AsList() ?? throw TypeError("a list");

    public SmoltSet? AsSet() => reference as SmoltSet;

    public SmoltSet GetSet() => AsSet() ?? throw TypeError("a set");

    public SmoltMap? AsMap() => reference as SmoltMap;

    public SmoltMap GetMap() => AsMap() ?? throw TypeError("a map");

    public SmoltModule? AsModule() => reference as SmoltModule;

    /// <summary>The name type() gives: "number", "string", "list" and so on.</summary>
    public string TypeName =>
        SmoltType switch
        {
            SmoltType.Nil => "nil",
            SmoltType.Bool => "boolean",
            SmoltType.Num => "number",
            SmoltType.Str => "string",
            SmoltType.List => "list",
            SmoltType.Set => "set",
            SmoltType.Map => "map",
            SmoltType.Instance => "instance",
            SmoltType.Class => "class",
            SmoltType.Callable => "function",
            SmoltType.Module => "module",
            SmoltType.Native => reference switch
            {
                NativeObject { Value: StandardLibrary.ErrorValue } => "error",
                NativeObject { Value: StandardLibrary.Generator } => "generator",
                _ => "object",
            },
            SmoltType.Enum => "enum",
            _ => SmoltType.ToString().ToLowerInvariant(),
        };

    public NativeObject? AsNative() => reference as NativeObject;

    private RuntimeError TypeError(string expected) =>
        new($"Expected {expected} but got {Described}.") { Kind = ErrorKinds.Type };

    /// <summary>
    /// The value's type for a message, with its article: "nil", "a string", "an instance of
    /// Point", "the class Point".
    /// </summary>
    public string Described =>
        SmoltType switch
        {
            SmoltType.Nil => "nil",
            SmoltType.Instance => $"an instance of {GetSmoltInstance().Class.Name}",
            SmoltType.Class when reference is ScriptTrait trait => $"the trait {trait.Name}",
            SmoltType.Class => $"the class {ToString().Trim('<', '>').Split(' ')[^1]}",
            SmoltType.Enum => $"the enum value {ToString()}",
            SmoltType.Native when TypeName == "object" => $"a {AsNative()!.Type.Name} object",
            _ => TypeName is ['a' or 'e' or 'i' or 'o' or 'u', ..]
                ? $"an {TypeName}"
                : $"a {TypeName}",
        };

    public bool IsTruthy() =>
        SmoltType switch
        {
            SmoltType.Nil => false,
            SmoltType.Bool => number != 0,
            _ => true,
        };

    /// <summary>Raises this number to the other (**).</summary>
    public SmoltObject Power(SmoltObject other) =>
        IsNumber && other.IsNumber ? Pow(this, other) : throw OperandError("**", this, other);

    public SmoltObject Modulus(SmoltObject other) =>
        IsNumber && other.IsNumber ? Remainder(this, other) : throw OperandError("%", this, other);

    /// <summary>
    /// Adds numbers; concatenates or appends to a list on the left; otherwise, if
    /// either side is a string, concatenates the printed forms of both sides.
    /// </summary>
    public static SmoltObject operator +(SmoltObject left, SmoltObject right)
    {
        if (left.IsNumber && right.IsNumber)
            return Add(left, right);

        if (left.IsList && right.IsList)
            return new SmoltObject(new SmoltList(left.GetList(), right.GetList()));

        if (left.IsList)
            return new SmoltObject(new SmoltList(left.GetList(), right));

        if (left.IsSet && right.IsSet)
            return new SmoltObject(left.GetSet().Union(right.GetSet().Items));

        if (left.IsNative && DateArithmetic(left, right, add: true) is { } later)
            return later;

        if (left.IsStr || right.IsStr)
            return new SmoltObject(left.ToString() + right.ToString());

        throw OperandError("+", left, right);
    }

    /// <summary>
    /// Subtracts numbers; for two sets, the items of the left that aren't in the right; for two
    /// dates, the seconds between them, and for a date and a number, the date that many seconds before.
    /// </summary>
    public static SmoltObject operator -(SmoltObject left, SmoltObject right)
    {
        if (left.IsNumber && right.IsNumber)
            return Subtract(left, right);

        if (left.IsSet && right.IsSet)
            return new SmoltObject(left.GetSet().Difference(right.GetSet().Items));

        if (left.IsNative && DateArithmetic(left, right, add: false) is { } difference)
            return difference;

        throw OperandError("-", left, right);
    }

    public static SmoltObject operator /(SmoltObject left, SmoltObject right) =>
        left.IsNumber && right.IsNumber
            ? Divide(left, right)
            : throw OperandError("/", left, right);

    public static SmoltObject operator *(SmoltObject left, SmoltObject right) =>
        left.IsNumber && right.IsNumber
            ? Multiply(left, right)
            : throw OperandError("*", left, right);

    public static SmoltObject operator -(SmoltObject right) =>
        right.IsNumber
            ? Negate(right)
            : throw new RuntimeError($"Cannot apply operator '-' to {right.Described}.")
            {
                Kind = ErrorKinds.Type,
            };

    public static SmoltObject operator !(SmoltObject right) => FromBool(!right.IsTruthy());

    public static SmoltObject operator ++(SmoltObject right) =>
        right.IsNumber
            ? Add(right, One)
            : throw new RuntimeError($"Cannot apply operator '++' to {right.Described}.")
            {
                Kind = ErrorKinds.Type,
            };

    public static SmoltObject operator --(SmoltObject right) =>
        right.IsNumber
            ? Subtract(right, One)
            : throw new RuntimeError($"Cannot apply operator '--' to {right.Described}.")
            {
                Kind = ErrorKinds.Type,
            };

    public static bool operator >(SmoltObject left, SmoltObject right) =>
        Compare(">", left, right) > 0;

    public static bool operator <(SmoltObject left, SmoltObject right) =>
        Compare("<", left, right) < 0;

    public static bool operator >=(SmoltObject left, SmoltObject right) =>
        Compare(">=", left, right) >= 0;

    public static bool operator <=(SmoltObject left, SmoltObject right) =>
        Compare("<=", left, right) <= 0;

    private static int Compare(string op, SmoltObject left, SmoltObject right)
    {
        if (left.IsNumber && right.IsNumber)
            return CompareNumbers(left, right);

        if (left.IsStr && right.IsStr)
            return string.CompareOrdinal((string)left.reference!, (string)right.reference!);

        if (DateOrder(left, right) is { } dates)
            return dates;

        // An instance whose class has compare(other), on either side.
        if (left.reference is SmoltInstance first && first.CompareTo(right) is { } order)
            return order;
        if (right.reference is SmoltInstance second && second.CompareTo(left) is { } reversed)
            return -reversed;

        if (left.IsList && right.IsList)
            return CompareLists(op, left.GetList(), right.GetList());

        throw OperandError(op, left, right);
    }

    /// <summary>Two lists by their first items that differ; when one runs out first, it comes first.</summary>
    private static int CompareLists(string op, SmoltList left, SmoltList right)
    {
        using Nesting level = Nesting.Enter("compare");
        int shared = Math.Min(left.Items.Count, right.Items.Count);
        for (int i = 0; i < shared; i++)
        {
            SmoltObject a = left.Items[i],
                b = right.Items[i];
            // Equal items need no order, so two keys may share a nil or a boolean.
            if (a.IsList && b.IsList)
            {
                if (CompareLists(op, a.GetList(), b.GetList()) is var inner and not 0)
                    return inner;
            }
            else if (a != b && Compare(op, a, b) is var order and not 0)
                return order;
        }

        return left.Items.Count.CompareTo(right.Items.Count);
    }

    private static RuntimeError OperandError(string op, SmoltObject left, SmoltObject right) =>
        new($"Cannot apply operator '{op}' to {left.Described} and {right.Described}.")
        {
            Kind = ErrorKinds.Type,
        };

    /// <summary>
    /// Smolt equality: by value for nil, booleans, numbers, strings, lists, sets and maps; for
    /// instances by their class's equals(other) while a script runs, if it has one; by identity
    /// otherwise. An exact number and a double are compared as doubles.
    /// </summary>
    public static bool operator ==(SmoltObject left, SmoltObject right)
    {
        if (left.SmoltType != right.SmoltType)
            return false;

        return left.SmoltType switch
        {
            SmoltType.Nil => true,
            SmoltType.Num => NumbersEqual(left, right),
            SmoltType.Bool => left.number == right.number,
            SmoltType.Str => (string)left.reference! == (string)right.reference!,
            SmoltType.List or SmoltType.Set or SmoltType.Map => ContentsEqual(left, right),
            SmoltType.Enum => left.reference!.Equals(right.reference),
            // By the class's equals(other) when it has one, otherwise the same instance.
            SmoltType.Instance => ((SmoltInstance)left.reference!).IsEqualTo(
                (SmoltInstance)right.reference!
            ),
            // The same .NET object, though each read of it from .NET wraps it anew.
            SmoltType.Native => Equals(
                ((NativeObject)left.reference!).Value,
                ((NativeObject)right.reference!).Value
            ),
            _ => ReferenceEquals(left.reference, right.reference),
        };
    }

    public static bool operator !=(SmoltObject left, SmoltObject right) => !(left == right);

    /// <summary>Two lists, sets or maps of one type compared item by item, a level deeper each time.</summary>
    private static bool ContentsEqual(SmoltObject left, SmoltObject right)
    {
        if (ReferenceEquals(left.reference, right.reference))
            return true;

        using Nesting level = Nesting.Enter("compare");
        return left.SmoltType switch
        {
            SmoltType.List => left.GetList().ContentEquals(right.GetList()),
            SmoltType.Set => left.GetSet().ContentEquals(right.GetSet()),
            _ => left.GetMap().ContentEquals(right.GetMap()),
        };
    }

    public bool Equals(SmoltObject other) => this == other;

    /// <summary>
    /// The same value, not just an equal one: the same type, number and object. Used where an
    /// object's identity matters, such as whether a global still holds its built-in.
    /// </summary>
    internal bool IsSameAs(SmoltObject other) =>
        SmoltType == other.SmoltType
        && number.Equals(other.number)
        && ReferenceEquals(reference, other.reference);

    /// <summary>Compares with <see cref="IsSameAs"/>, for snapshots that check whether anything changed.</summary>
    internal static readonly IEqualityComparer<SmoltObject> Identity = new IdentityComparer();

    private sealed class IdentityComparer : IEqualityComparer<SmoltObject>
    {
        public bool Equals(SmoltObject x, SmoltObject y) => x.IsSameAs(y);

        public int GetHashCode(SmoltObject obj) =>
            HashCode.Combine(obj.SmoltType, obj.number, obj.reference);
    }

    public override bool Equals(object? obj) => obj is SmoltObject other && this == other;

    /// <summary>
    /// Consistent with ==, so values work as set items and map keys. Lists, sets and maps hash
    /// by content: changing one after using it as a key means it can no longer be found. A number
    /// hashes as its double, so an exact number and a double that are equal hash alike.
    /// </summary>
    public override int GetHashCode() => Hash(0);

    /// <summary>
    /// How many levels of lists, sets, maps and data instances a hash looks into. Below that a
    /// collection hashes by its type and size, which equal values share, so the hash still
    /// agrees with ==, and a value that holds itself, or nests deeply, hashes in a few steps.
    /// </summary>
    internal const int HashDepth = 4;

    internal int Hash(int depth) =>
        SmoltType switch
        {
            SmoltType.Nil or SmoltType.Bool => HashCode.Combine(SmoltType, number),
            SmoltType.Num => HashCode.Combine(SmoltType, DoubleValue == 0 ? 0.0 : DoubleValue),
            SmoltType.Str => HashCode.Combine(SmoltType, (string)reference!),
            SmoltType.List or SmoltType.Set or SmoltType.Map => ContentsHash(depth),
            SmoltType.Native => HashCode.Combine(SmoltType, ((NativeObject)reference!).Value),
            SmoltType.Instance => ((SmoltInstance)reference!).HashCode(depth),
            _ => HashCode.Combine(SmoltType, reference),
        };

    // Loops, not LINQ: a lambda capturing depth would allocate on every hash, even a string's.
    private int ContentsHash(int depth)
    {
        int hash = (int)SmoltType;
        switch (SmoltType)
        {
            case SmoltType.List:
                IList<SmoltObject> items = GetList().Items;
                if (depth >= HashDepth)
                    return HashCode.Combine(hash, items.Count);
                foreach (SmoltObject item in items)
                    hash = HashCode.Combine(hash, item.Hash(depth + 1));
                return hash;
            case SmoltType.Set:
                SmoltSet set = GetSet();
                if (depth >= HashDepth)
                    return HashCode.Combine(hash, set.Count);
                foreach (SmoltObject item in set.Items)
                    hash ^= item.Hash(depth + 1);
                return hash;
            default:
                SmoltMap map = GetMap();
                if (depth >= HashDepth)
                    return HashCode.Combine(hash, map.Count);
                foreach ((SmoltObject key, SmoltObject value) in map.Entries)
                    hash ^= HashCode.Combine(key.Hash(depth + 1), value.Hash(depth + 1));
                return hash;
        }
    }

    /// <summary>How the value appears inside a list, set or map: strings are quoted and escaped.</summary>
    public string Repr() =>
        IsStr
            ? "\""
                + ((string)reference!)
                    .Replace("\\", "\\\\")
                    .Replace("\"", "\\\"")
                    .Replace("\n", "\\n")
                    .Replace("\t", "\\t")
                + "\""
            : ToString();

    public override string ToString() =>
        SmoltType switch
        {
            SmoltType.Nil => "nil",
            SmoltType.Bool => number != 0 ? "true" : "false",
            SmoltType.Num => NumberText(),
            SmoltType.Str => (string)reference!,
            SmoltType.Class => reference is HostType or ScriptEnum or ScriptTrait
                ? reference.ToString()!
                : $"<class {GetClass().Name}>",
            SmoltType.List or SmoltType.Set or SmoltType.Map => reference!.ToString()!,
            _ => reference?.ToString() ?? "nil",
        };
}
