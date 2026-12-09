using System.Globalization;

namespace Smolt.Runtime;

/// <summary>
/// A Smolt runtime value: a type tag plus either a number or a reference.
/// Instances are immutable and freely shared (between variables, AST literals
/// and lists), so operators always return new values.
/// Type errors are thrown as <see cref="RuntimeError"/>s without a token; the
/// interpreter attaches the location.
/// </summary>
public sealed class SmoltObject : IEquatable<SmoltObject>
{
    public static readonly SmoltObject Nil = new(SmoltType.Nil, 0, null);
    public static readonly SmoltObject True = new(SmoltType.Bool, 1, null);
    public static readonly SmoltObject False = new(SmoltType.Bool, 0, null);

    private readonly double number;
    private readonly object? reference;

    private SmoltObject(SmoltType type, double number, object? reference)
    {
        SmoltType = type;
        this.number = number;
        this.reference = reference;
    }

    public SmoltObject(double num) : this(SmoltType.Num, num, null) { }
    public SmoltObject(string str) : this(SmoltType.Str, 0, str) { }
    public SmoltObject(SmoltList list) : this(SmoltType.List, 0, list) { }
    public SmoltObject(List<SmoltObject> list) : this(SmoltType.List, 0, new SmoltList(list)) { }
    public SmoltObject(SmoltSet set) : this(SmoltType.Set, 0, set) { }
    public SmoltObject(SmoltMap map) : this(SmoltType.Map, 0, map) { }
    public SmoltObject(SmoltModule module) : this(SmoltType.Module, 0, module) { }
    public SmoltObject(SmoltInstance instance) : this(SmoltType.Instance, 0, instance) { }
    public SmoltObject(SmoltNativeInstance nativeInstance) : this(SmoltType.NativeInstance, 0, nativeInstance) { }
    public SmoltObject(SmoltClass @class) : this(SmoltType.Class, 0, @class) { }
    public SmoltObject(ISmoltCallable callable) : this(SmoltType.Callable, 0, callable) { }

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
    public bool IsNativeInstance => SmoltType == SmoltType.NativeInstance;

    public double? AsNumber() => IsNumber ? number : null;
    public double GetNumber() => IsNumber ? number : throw TypeError("a number");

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

    public SmoltList? AsList() => reference as SmoltList;
    public SmoltList GetList() => AsList() ?? throw TypeError("a list");

    public SmoltSet? AsSet() => reference as SmoltSet;
    public SmoltSet GetSet() => AsSet() ?? throw TypeError("a set");

    public SmoltMap? AsMap() => reference as SmoltMap;
    public SmoltMap GetMap() => AsMap() ?? throw TypeError("a map");

    public SmoltModule? AsModule() => reference as SmoltModule;

    /// <summary>The name type() gives: "number", "string", "list" and so on.</summary>
    public string TypeName => SmoltType switch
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
        SmoltType.NativeInstance or SmoltType.Module => "module",
        _ => SmoltType.ToString().ToLowerInvariant()
    };

    public SmoltNativeInstance? AsNativeInstance() => reference as SmoltNativeInstance;
    public SmoltNativeInstance GetNativeInstance() => AsNativeInstance() ?? throw TypeError("a native instance");

    private RuntimeError TypeError(string expected) => new($"Expected {expected} but got {SmoltType}.");

    public bool IsTruthy() => SmoltType switch
    {
        SmoltType.Nil => false,
        SmoltType.Bool => number != 0,
        _ => true
    };

    public SmoltObject Power(SmoltObject other) =>
        IsNumber && other.IsNumber
            ? new SmoltObject(Math.Pow(number, other.number))
            : throw OperandError("^", this, other);

    public SmoltObject Modulus(SmoltObject other) =>
        IsNumber && other.IsNumber
            ? new SmoltObject(number % other.number)
            : throw OperandError("%", this, other);

    /// <summary>
    /// Adds numbers; concatenates or appends to a list on the left; otherwise, if
    /// either side is a string, concatenates the printed forms of both sides.
    /// </summary>
    public static SmoltObject operator +(SmoltObject left, SmoltObject right)
    {
        if (left.IsNumber && right.IsNumber)
            return new SmoltObject(left.number + right.number);

        if (left.IsList && right.IsList)
            return new SmoltObject(new SmoltList(left.GetList(), right.GetList()));

        if (left.IsList)
            return new SmoltObject(new SmoltList(left.GetList(), right));

        if (left.IsSet && right.IsSet)
            return new SmoltObject(left.GetSet().Union(right.GetSet().Items));

        if (left.IsStr || right.IsStr)
            return new SmoltObject(left.ToString() + right.ToString());

        throw OperandError("+", left, right);
    }

    /// <summary>Subtracts numbers; for two sets, the items of the left that aren't in the right.</summary>
    public static SmoltObject operator -(SmoltObject left, SmoltObject right)
    {
        if (left.IsNumber && right.IsNumber)
            return new SmoltObject(left.number - right.number);

        if (left.IsSet && right.IsSet)
            return new SmoltObject(left.GetSet().Difference(right.GetSet().Items));

        throw OperandError("-", left, right);
    }

    public static SmoltObject operator /(SmoltObject left, SmoltObject right) =>
        left.IsNumber && right.IsNumber
            ? new SmoltObject(left.number / right.number)
            : throw OperandError("/", left, right);

    public static SmoltObject operator *(SmoltObject left, SmoltObject right) =>
        left.IsNumber && right.IsNumber
            ? new SmoltObject(left.number * right.number)
            : throw OperandError("*", left, right);

    public static SmoltObject operator -(SmoltObject right) =>
        right.IsNumber
            ? new SmoltObject(-right.number)
            : throw new RuntimeError($"Cannot apply operator '-' to operand of type {right.SmoltType}.");

    public static SmoltObject operator !(SmoltObject right) => FromBool(!right.IsTruthy());

    public static SmoltObject operator ++(SmoltObject right) =>
        right.IsNumber
            ? new SmoltObject(right.number + 1)
            : throw new RuntimeError($"Cannot apply operator '++' to operand of type {right.SmoltType}.");

    public static SmoltObject operator --(SmoltObject right) =>
        right.IsNumber
            ? new SmoltObject(right.number - 1)
            : throw new RuntimeError($"Cannot apply operator '--' to operand of type {right.SmoltType}.");

    public static bool operator >(SmoltObject left, SmoltObject right) => Compare(">", left, right) > 0;
    public static bool operator <(SmoltObject left, SmoltObject right) => Compare("<", left, right) < 0;
    public static bool operator >=(SmoltObject left, SmoltObject right) => Compare(">=", left, right) >= 0;
    public static bool operator <=(SmoltObject left, SmoltObject right) => Compare("<=", left, right) <= 0;

    private static int Compare(string op, SmoltObject left, SmoltObject right)
    {
        if (left.IsNumber && right.IsNumber)
            return left.number.CompareTo(right.number);

        if (left.IsStr && right.IsStr)
            return string.CompareOrdinal((string)left.reference!, (string)right.reference!);

        throw OperandError(op, left, right);
    }

    private static RuntimeError OperandError(string op, SmoltObject left, SmoltObject right) =>
        new($"Cannot apply operator '{op}' to operands of type {left.SmoltType} and {right.SmoltType}.");

    /// <summary>Smolt equality: by value for nil, booleans, numbers, strings, lists, sets and maps; by identity otherwise.</summary>
    public static bool operator ==(SmoltObject? left, SmoltObject? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null) return false;
        if (left.SmoltType != right.SmoltType) return false;

        return left.SmoltType switch
        {
            SmoltType.Nil => true,
            SmoltType.Num => left.number == right.number,
            SmoltType.Bool => left.number == right.number,
            SmoltType.Str => (string)left.reference! == (string)right.reference!,
            SmoltType.List => left.GetList().ContentEquals(right.GetList()),
            SmoltType.Set => left.GetSet().ContentEquals(right.GetSet()),
            SmoltType.Map => left.GetMap().ContentEquals(right.GetMap()),
            _ => ReferenceEquals(left.reference, right.reference)
        };
    }

    public static bool operator !=(SmoltObject? left, SmoltObject? right) => !(left == right);

    public bool Equals(SmoltObject? other) => this == other;

    public override bool Equals(object? obj) => obj is SmoltObject other && this == other;

    /// <summary>
    /// Consistent with ==, so values work as set items and map keys. Lists, sets and maps hash
    /// by content: changing one after using it as a key means it can no longer be found.
    /// </summary>
    public override int GetHashCode() => SmoltType switch
    {
        SmoltType.Nil or SmoltType.Bool => HashCode.Combine(SmoltType, number),
        SmoltType.Num => HashCode.Combine(SmoltType, number == 0 ? 0.0 : number),
        SmoltType.Str => HashCode.Combine(SmoltType, (string)reference!),
        SmoltType.List => GetList().Items.Aggregate((int)SmoltType, HashCode.Combine),
        SmoltType.Set => GetSet().Items.Aggregate((int)SmoltType, (hash, item) => hash ^ item.GetHashCode()),
        SmoltType.Map => GetMap().Entries.Aggregate((int)SmoltType, (hash, e) => hash ^ HashCode.Combine(e.Key, e.Value)),
        _ => HashCode.Combine(SmoltType, reference)
    };

    /// <summary>How the value appears inside a list, set or map: strings are quoted and escaped.</summary>
    public string Repr() => IsStr
        ? "\"" + ((string)reference!).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\t", "\\t") + "\""
        : ToString();

    public override string ToString() => SmoltType switch
    {
        SmoltType.Nil => "nil",
        SmoltType.Bool => number != 0 ? "true" : "false",
        SmoltType.Num => number.ToString(CultureInfo.InvariantCulture),
        SmoltType.Str => (string)reference!,
        SmoltType.Class => $"<class {GetClass().Name}>",
        SmoltType.List or SmoltType.Set or SmoltType.Map => reference!.ToString()!,
        _ => reference?.ToString() ?? "nil"
    };
}
