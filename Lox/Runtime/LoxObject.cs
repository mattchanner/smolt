using System.Globalization;

namespace Lox.Runtime;

/// <summary>
/// A Lox runtime value: a type tag plus either a number or a reference.
/// Instances are immutable and freely shared (between variables, AST literals
/// and lists), so operators always return new values.
/// Type errors are thrown as <see cref="RuntimeError"/>s without a token; the
/// interpreter attaches the location.
/// </summary>
public sealed class LoxObject : IEquatable<LoxObject>
{
    public static readonly LoxObject Nil = new(LoxType.Nil, 0, null);
    public static readonly LoxObject True = new(LoxType.Bool, 1, null);
    public static readonly LoxObject False = new(LoxType.Bool, 0, null);

    private readonly double number;
    private readonly object? reference;

    private LoxObject(LoxType type, double number, object? reference)
    {
        LoxType = type;
        this.number = number;
        this.reference = reference;
    }

    public LoxObject(double num) : this(LoxType.Num, num, null) { }
    public LoxObject(string str) : this(LoxType.Str, 0, str) { }
    public LoxObject(LoxList list) : this(LoxType.List, 0, list) { }
    public LoxObject(List<LoxObject> list) : this(LoxType.List, 0, new LoxList(list)) { }
    public LoxObject(LoxSet set) : this(LoxType.Set, 0, set) { }
    public LoxObject(LoxMap map) : this(LoxType.Map, 0, map) { }
    public LoxObject(LoxModule module) : this(LoxType.Module, 0, module) { }
    public LoxObject(LoxInstance instance) : this(LoxType.Instance, 0, instance) { }
    public LoxObject(LoxNativeInstance nativeInstance) : this(LoxType.NativeInstance, 0, nativeInstance) { }
    public LoxObject(LoxClass @class) : this(LoxType.Class, 0, @class) { }
    public LoxObject(ILoxCallable callable) : this(LoxType.Callable, 0, callable) { }

    public static LoxObject FromBool(bool value) => value ? True : False;

    public LoxType LoxType { get; }

    public bool IsClass => LoxType == LoxType.Class;
    public bool IsNumber => LoxType == LoxType.Num;
    public bool IsStr => LoxType == LoxType.Str;
    public bool IsNil => LoxType == LoxType.Nil;
    public bool IsBool => LoxType == LoxType.Bool;
    public bool IsList => LoxType == LoxType.List;
    public bool IsSet => LoxType == LoxType.Set;
    public bool IsMap => LoxType == LoxType.Map;
    public bool IsCallable => LoxType is LoxType.Callable or LoxType.Class;
    public bool IsInstance => LoxType == LoxType.Instance;
    public bool IsNativeInstance => LoxType == LoxType.NativeInstance;

    public double? AsNumber() => IsNumber ? number : null;
    public double GetNumber() => IsNumber ? number : throw TypeError("a number");

    public string? AsString() => reference as string;
    public string GetString() => reference as string ?? throw TypeError("a string");

    public bool? AsBool() => IsBool ? number != 0 : null;
    public bool GetBool() => IsBool ? number != 0 : throw TypeError("a boolean");

    public ILoxCallable? AsCallable() => reference as ILoxCallable;
    public ILoxCallable GetCallable() => AsCallable() ?? throw TypeError("callable");

    public LoxInstance? AsLoxInstance() => reference as LoxInstance;
    public LoxInstance GetLoxInstance() => AsLoxInstance() ?? throw TypeError("an instance");

    public LoxClass? AsClass() => reference as LoxClass;
    public LoxClass GetClass() => AsClass() ?? throw TypeError("a class");

    public LoxList? AsList() => reference as LoxList;
    public LoxList GetList() => AsList() ?? throw TypeError("a list");

    public LoxSet? AsSet() => reference as LoxSet;
    public LoxSet GetSet() => AsSet() ?? throw TypeError("a set");

    public LoxMap? AsMap() => reference as LoxMap;
    public LoxMap GetMap() => AsMap() ?? throw TypeError("a map");

    public LoxModule? AsModule() => reference as LoxModule;

    /// <summary>The name type() gives: "number", "string", "list" and so on.</summary>
    public string TypeName => LoxType switch
    {
        LoxType.Nil => "nil",
        LoxType.Bool => "boolean",
        LoxType.Num => "number",
        LoxType.Str => "string",
        LoxType.List => "list",
        LoxType.Set => "set",
        LoxType.Map => "map",
        LoxType.Instance => "instance",
        LoxType.Class => "class",
        LoxType.Callable => "function",
        LoxType.NativeInstance or LoxType.Module => "module",
        _ => LoxType.ToString().ToLowerInvariant()
    };

    public LoxNativeInstance? AsNativeInstance() => reference as LoxNativeInstance;
    public LoxNativeInstance GetNativeInstance() => AsNativeInstance() ?? throw TypeError("a native instance");

    private RuntimeError TypeError(string expected) => new($"Expected {expected} but got {LoxType}.");

    public bool IsTruthy() => LoxType switch
    {
        LoxType.Nil => false,
        LoxType.Bool => number != 0,
        _ => true
    };

    public LoxObject Power(LoxObject other) =>
        IsNumber && other.IsNumber
            ? new LoxObject(Math.Pow(number, other.number))
            : throw OperandError("^", this, other);

    public LoxObject Modulus(LoxObject other) =>
        IsNumber && other.IsNumber
            ? new LoxObject(number % other.number)
            : throw OperandError("%", this, other);

    /// <summary>
    /// Adds numbers; concatenates or appends to a list on the left; otherwise, if
    /// either side is a string, concatenates the printed forms of both sides.
    /// </summary>
    public static LoxObject operator +(LoxObject left, LoxObject right)
    {
        if (left.IsNumber && right.IsNumber)
            return new LoxObject(left.number + right.number);

        if (left.IsList && right.IsList)
            return new LoxObject(new LoxList(left.GetList(), right.GetList()));

        if (left.IsList)
            return new LoxObject(new LoxList(left.GetList(), right));

        if (left.IsSet && right.IsSet)
            return new LoxObject(left.GetSet().Union(right.GetSet().Items));

        if (left.IsStr || right.IsStr)
            return new LoxObject(left.ToString() + right.ToString());

        throw OperandError("+", left, right);
    }

    /// <summary>Subtracts numbers; for two sets, the items of the left that aren't in the right.</summary>
    public static LoxObject operator -(LoxObject left, LoxObject right)
    {
        if (left.IsNumber && right.IsNumber)
            return new LoxObject(left.number - right.number);

        if (left.IsSet && right.IsSet)
            return new LoxObject(left.GetSet().Difference(right.GetSet().Items));

        throw OperandError("-", left, right);
    }

    public static LoxObject operator /(LoxObject left, LoxObject right) =>
        left.IsNumber && right.IsNumber
            ? new LoxObject(left.number / right.number)
            : throw OperandError("/", left, right);

    public static LoxObject operator *(LoxObject left, LoxObject right) =>
        left.IsNumber && right.IsNumber
            ? new LoxObject(left.number * right.number)
            : throw OperandError("*", left, right);

    public static LoxObject operator -(LoxObject right) =>
        right.IsNumber
            ? new LoxObject(-right.number)
            : throw new RuntimeError($"Cannot apply operator '-' to operand of type {right.LoxType}.");

    public static LoxObject operator !(LoxObject right) => FromBool(!right.IsTruthy());

    public static LoxObject operator ++(LoxObject right) =>
        right.IsNumber
            ? new LoxObject(right.number + 1)
            : throw new RuntimeError($"Cannot apply operator '++' to operand of type {right.LoxType}.");

    public static LoxObject operator --(LoxObject right) =>
        right.IsNumber
            ? new LoxObject(right.number - 1)
            : throw new RuntimeError($"Cannot apply operator '--' to operand of type {right.LoxType}.");

    public static bool operator >(LoxObject left, LoxObject right) => Compare(">", left, right) > 0;
    public static bool operator <(LoxObject left, LoxObject right) => Compare("<", left, right) < 0;
    public static bool operator >=(LoxObject left, LoxObject right) => Compare(">=", left, right) >= 0;
    public static bool operator <=(LoxObject left, LoxObject right) => Compare("<=", left, right) <= 0;

    private static int Compare(string op, LoxObject left, LoxObject right)
    {
        if (left.IsNumber && right.IsNumber)
            return left.number.CompareTo(right.number);

        if (left.IsStr && right.IsStr)
            return string.CompareOrdinal((string)left.reference!, (string)right.reference!);

        throw OperandError(op, left, right);
    }

    private static RuntimeError OperandError(string op, LoxObject left, LoxObject right) =>
        new($"Cannot apply operator '{op}' to operands of type {left.LoxType} and {right.LoxType}.");

    /// <summary>Lox equality: by value for nil, booleans, numbers, strings, lists, sets and maps; by identity otherwise.</summary>
    public static bool operator ==(LoxObject? left, LoxObject? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null) return false;
        if (left.LoxType != right.LoxType) return false;

        return left.LoxType switch
        {
            LoxType.Nil => true,
            LoxType.Num => left.number == right.number,
            LoxType.Bool => left.number == right.number,
            LoxType.Str => (string)left.reference! == (string)right.reference!,
            LoxType.List => left.GetList().ContentEquals(right.GetList()),
            LoxType.Set => left.GetSet().ContentEquals(right.GetSet()),
            LoxType.Map => left.GetMap().ContentEquals(right.GetMap()),
            _ => ReferenceEquals(left.reference, right.reference)
        };
    }

    public static bool operator !=(LoxObject? left, LoxObject? right) => !(left == right);

    public bool Equals(LoxObject? other) => this == other;

    public override bool Equals(object? obj) => obj is LoxObject other && this == other;

    /// <summary>
    /// Consistent with ==, so values work as set items and map keys. Lists, sets and maps hash
    /// by content: changing one after using it as a key means it can no longer be found.
    /// </summary>
    public override int GetHashCode() => LoxType switch
    {
        LoxType.Nil or LoxType.Bool => HashCode.Combine(LoxType, number),
        LoxType.Num => HashCode.Combine(LoxType, number == 0 ? 0.0 : number),
        LoxType.Str => HashCode.Combine(LoxType, (string)reference!),
        LoxType.List => GetList().Items.Aggregate((int)LoxType, HashCode.Combine),
        LoxType.Set => GetSet().Items.Aggregate((int)LoxType, (hash, item) => hash ^ item.GetHashCode()),
        LoxType.Map => GetMap().Entries.Aggregate((int)LoxType, (hash, e) => hash ^ HashCode.Combine(e.Key, e.Value)),
        _ => HashCode.Combine(LoxType, reference)
    };

    /// <summary>How the value appears inside a list, set or map: strings are quoted and escaped.</summary>
    public string Repr() => IsStr
        ? "\"" + ((string)reference!).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\t", "\\t") + "\""
        : ToString();

    public override string ToString() => LoxType switch
    {
        LoxType.Nil => "nil",
        LoxType.Bool => number != 0 ? "true" : "false",
        LoxType.Num => number.ToString(CultureInfo.InvariantCulture),
        LoxType.Str => (string)reference!,
        LoxType.Class => $"<class {GetClass().Name}>",
        LoxType.List or LoxType.Set or LoxType.Map => reference!.ToString()!,
        _ => reference?.ToString() ?? "nil"
    };
}
