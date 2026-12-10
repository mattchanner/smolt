using System.Globalization;
using Smolt.Parser;

namespace Smolt.Runtime;

/// <summary>What a native method returns, so tooling can follow the value's type.</summary>
public enum ResultKind
{
    Unknown,
    Nil,
    Bool,
    Number,
    String,
    List,
    Set,
    Map,

    /// <summary>The same kind of value as the receiver, e.g. list.sort() returns the list.</summary>
    Same
}

/// <param name="self">The receiver: the string, list, set or map; nil for global functions and modules.</param>
public delegate SmoltObject NativeBody(Interpreter interpreter, SmoltObject self, SmoltObject[] arguments);

/// <summary>
/// A method of a built-in type or module, or a global function. The same object drives the
/// runtime and the editor: the signatures are what completion and signature help show, and
/// their parameter counts are the argument counts the method accepts.
/// </summary>
public sealed class NativeMethod
{
    private readonly NativeBody body;

    public NativeMethod(string name, string documentation, ResultKind returns, NativeBody body, params string[] signatures)
    {
        Name = name;
        Documentation = documentation;
        Returns = returns;
        Signatures = signatures;
        this.body = body;

        ArgumentCounts = signatures.Select(CountParameters).Distinct().Order().ToArray();
    }

    public string Name { get; }

    /// <summary>For example "substring(start)" and "substring(start, end)".</summary>
    public IReadOnlyList<string> Signatures { get; }

    public string Documentation { get; }

    public ResultKind Returns { get; }

    /// <summary>The numbers of arguments the method accepts, in order.</summary>
    public IReadOnlyList<int> ArgumentCounts { get; }

    public SmoltObject Invoke(Interpreter interpreter, SmoltObject self, SmoltObject[] arguments)
    {
        if (!ArgumentCounts.Contains(arguments.Length))
        {
            string expected = ArgumentCounts.Count == 1
                ? ArgumentCounts[0].ToString(CultureInfo.InvariantCulture)
                : string.Join(", ", ArgumentCounts.SkipLast(1)) + " or " + ArgumentCounts[^1];
            throw new RuntimeError($"Expected {expected} arguments but got {arguments.Length}.");
        }

        return body(interpreter, self, arguments);
    }

    /// <summary>A callable value for this method on a receiver.</summary>
    public ISmoltCallable Bind(SmoltObject self) => new Bound(this, self);

    private static int CountParameters(string signature)
    {
        int open = signature.IndexOf('('), close = signature.LastIndexOf(')');
        string inside = signature[(open + 1)..close];
        return inside.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
    }

    private sealed class Bound(NativeMethod method, SmoltObject self) : ISmoltCallable
    {
        public int Arity => method.ArgumentCounts.Count == 1 ? method.ArgumentCounts[0] : ISmoltCallable.Variadic;

        public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments) => method.Invoke(interpreter, self, arguments);

        public override string ToString() => "<native fn>";
    }
}

/// <summary>The methods of a built-in type (String, List, Set, Map) or module (Random, File).</summary>
public sealed class NativeType
{
    private readonly Dictionary<string, NativeMethod> byName;

    public NativeType(string name, string documentation, IEnumerable<NativeMethod> methods)
    {
        Name = name;
        Documentation = documentation;
        Methods = methods.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        byName = Methods.ToDictionary(m => m.Name);
    }

    /// <summary>As used in messages: "List", "String", "Random".</summary>
    public string Name { get; }

    public string Documentation { get; }

    public IReadOnlyList<NativeMethod> Methods { get; }

    public NativeMethod? Find(string name) => byName.GetValueOrDefault(name);

    public SmoltObject Get(SmoltObject self, Token name) =>
        Find(name.Lexeme) is { } method
            ? new SmoltObject(method.Bind(self))
            : throw new RuntimeError(name, $"{Name} does not contain a method named '{name.Lexeme}'.");
}

/// <summary>Argument helpers for native methods. Errors have no token; the interpreter adds the call's.</summary>
internal static class Native
{
    /// <summary>A whole number, as used for positions and counts.</summary>
    public static int Whole(SmoltObject value, string what)
    {
        double number = value.GetNumber();
        if (number != Math.Floor(number) || number < int.MinValue || number > int.MaxValue)
            throw new RuntimeError($"The {what} must be a whole number, not {value}.");

        return (int)number;
    }

    /// <summary>A position from 0 to count inclusive, as used for slices and inserts.</summary>
    public static int Position(SmoltObject value, int count, string what)
    {
        int position = Whole(value, what);
        if (position < 0 || position > count)
            throw new RuntimeError($"The {what} {position} is out of range (0 to {count}).");

        return position;
    }

    /// <summary>Calls a Smolt function passed to a native method, checking it takes the right arguments.</summary>
    public static SmoltObject Callback(Interpreter interpreter, SmoltObject function, string method, params SmoltObject[] arguments)
    {
        ISmoltCallable callable = function.AsCallable()
            ?? throw new RuntimeError($"{method} expects a function but got {function.TypeName}.");

        if (callable.Arity != ISmoltCallable.Variadic
            && (arguments.Length < callable.MinArity || arguments.Length > callable.Arity))
        {
            string parameters = arguments.Length == 1 ? "1 parameter" : $"{arguments.Length} parameters";
            throw new RuntimeError($"The function given to {method} must take {parameters}, but it takes {callable.Arity}.");
        }

        return callable.Call(interpreter, arguments);
    }

    /// <summary>The items of a list or set.</summary>
    public static IEnumerable<SmoltObject> Items(SmoltObject value, string method) =>
        value.AsList()?.Items as IEnumerable<SmoltObject>
        ?? value.AsSet()?.Items
        ?? throw new RuntimeError($"{method} expects a list or a set but got {value.TypeName}.");
}
