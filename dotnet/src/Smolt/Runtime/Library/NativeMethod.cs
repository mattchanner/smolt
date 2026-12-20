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
    Same,
}

/// <param name="self">The receiver: the string, list, set or map; nil for global functions and modules.</param>
public delegate SmoltObject NativeBody(
    Interpreter interpreter,
    SmoltObject self,
    SmoltObject[] arguments
);

/// <summary>
/// A method of a built-in type or module, or a global function. The same object drives the
/// runtime and the editor: the signatures are what completion and signature help show, and
/// their parameter counts are the argument counts the method accepts.
/// </summary>
public sealed class NativeMethod
{
    private readonly NativeBody body;

    public NativeMethod(
        string name,
        string documentation,
        ResultKind returns,
        NativeBody body,
        params string[] signatures
    )
    {
        Name = name;
        Documentation = documentation;
        Returns = returns;
        Signatures = signatures;
        this.body = body;

        ArgumentCounts = signatures.Select(CountParameters).Distinct().Order().ToArray();
        IsVariadic = signatures.Any(s => s.Contains("...", StringComparison.Ordinal));
    }

    public string Name { get; }

    /// <summary>For example "substring(start)" and "substring(start, end)".</summary>
    public IReadOnlyList<string> Signatures { get; }

    public string Documentation { get; }

    public ResultKind Returns { get; }

    /// <summary>For a module function that returns a .NET object: that object's members, so the editor can complete them.</summary>
    public Lazy<NativeType>? ReturnsObject { get; init; }

    /// <summary>
    /// The numbers of arguments the method accepts, in order. For a variadic method, whose last
    /// parameter is written "...values", the fewest: it takes any number from there.
    /// </summary>
    public IReadOnlyList<int> ArgumentCounts { get; }

    /// <summary>Whether a signature ends in a "...values" parameter, which takes any number of arguments.</summary>
    public bool IsVariadic { get; }

    /// <summary>
    /// For a .NET method, constructor or delegate: the shape of each parameter by position (the
    /// widest signature's length), null where it takes no keyed map or callback, or where the
    /// overloads disagree about the type.
    /// </summary>
    public IReadOnlyList<HostShape?> Parameters { get; init; } = [];

    /// <summary>
    /// For a .NET method, constructor or delegate: calls it with arguments given by the names of
    /// its parameters as well as by position. Null for the standard library's own methods.
    /// </summary>
    internal NamedCall? Named { get; init; }

    /// <summary>A call with named arguments: those by position, then each name with its value.</summary>
    internal delegate SmoltObject NamedCall(
        Interpreter interpreter,
        SmoltObject self,
        SmoltObject[] positional,
        IReadOnlyList<Token> names,
        SmoltObject[] named,
        string called
    );

    public SmoltObject Invoke(Interpreter interpreter, SmoltObject self, SmoltObject[] arguments)
    {
        if (IsVariadic)
        {
            if (arguments.Length < ArgumentCounts[0])
                throw new RuntimeError(
                    RuntimeError.WrongArgumentCount(
                        $"at least {ArgumentCounts[0]}",
                        arguments.Length
                    )
                )
                {
                    Kind = ErrorKinds.Arguments,
                };
        }
        else if (!ArgumentCounts.Contains(arguments.Length))
        {
            string expected =
                ArgumentCounts.Count == 1
                    ? ArgumentCounts[0].ToString(CultureInfo.InvariantCulture)
                    : string.Join(", ", ArgumentCounts.SkipLast(1)) + " or " + ArgumentCounts[^1];
            throw new RuntimeError(RuntimeError.WrongArgumentCount(expected, arguments.Length))
            {
                Kind = ErrorKinds.Arguments,
            };
        }

        return body(interpreter, self, arguments);
    }

    /// <summary>A callable value for this method on a receiver.</summary>
    public ISmoltCallable Bind(SmoltObject self) => new Bound(this, self);

    // A "...values" parameter isn't counted: it may take nothing.
    private static int CountParameters(string signature)
    {
        int open = signature.IndexOf('('),
            close = signature.LastIndexOf(')');
        string inside = signature[(open + 1)..close];
        return inside
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Count(p => !p.StartsWith("...", StringComparison.Ordinal));
    }

    internal sealed class Bound(NativeMethod method, SmoltObject self) : ISmoltCallable
    {
        public NativeMethod Method => method;

        /// <summary>The value the method is called on.</summary>
        public SmoltObject Self => self;

        public int Arity =>
            method.ArgumentCounts.Count == 1 && !method.IsVariadic
                ? method.ArgumentCounts[0]
                : ISmoltCallable.Variadic;

        public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments) =>
            method.Invoke(interpreter, self, arguments);

        public override string ToString() => "<native fn>";
    }
}

/// <summary>
/// A value read by name from a module or .NET object, such as Math.PI or response.status.
/// </summary>
/// <param name="Signature">How the editor shows it: "PI = 3.14159…" for a constant, otherwise the name.</param>
/// <param name="Get">Reads the value from the receiver (nil for a module).</param>
public sealed record NativeProperty(
    string Name,
    string Signature,
    string Documentation,
    ResultKind Returns,
    Func<Interpreter, SmoltObject, SmoltObject> Get
)
{
    /// <summary>For a value that is itself a module, its members, so the editor can follow it.</summary>
    public NativeType? Module { get; init; }

    /// <summary>
    /// For a type in a .NET namespace a script imported: the type, made when first asked for, so
    /// the editor can complete its statics and its constructor's arguments.
    /// </summary>
    public Lazy<HostType>? HostType { get; init; }

    /// <summary>
    /// Writes the value on the receiver, converting it as an argument is; null when the property
    /// is read-only. Only a .NET object's settable properties have one.
    /// </summary>
    public Action<Interpreter, SmoltObject, SmoltObject>? Set { get; init; }

    /// <summary>
    /// For a property of a .NET object whose value is another object (order.customer) an enum
    /// value or a date (read as a Date): what that value has, so the editor can complete order.customer.
    /// </summary>
    public Lazy<NativeType>? ReturnsObject { get; init; }

    /// <summary>What the editor completes after the value and a '.': a module's members or a type's statics.</summary>
    public NativeType? Members => Module ?? HostType?.Value.Statics;
}

/// <summary>
/// The methods of a built-in type (String, List, Set, Map), of a module (Random, File, or one
/// loaded from a .NET assembly) or of a .NET object a module returned, and its values.
/// </summary>
public sealed class NativeType
{
    private readonly Dictionary<string, NativeMethod> byName;
    private readonly Dictionary<string, NativeProperty> propertiesByName;

    /// <summary>Each name's method, or else its property, for <see cref="Get"/> to find in one lookup.</summary>
    private readonly Dictionary<string, object> members;

    public NativeType(
        string name,
        string documentation,
        IEnumerable<NativeMethod> methods,
        IEnumerable<NativeProperty>? properties = null
    )
    {
        Name = name;
        Documentation = documentation;
        Methods = methods.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        Properties = (properties ?? [])
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        byName = Methods.ToDictionary(m => m.Name);
        propertiesByName = Properties.ToDictionary(p => p.Name);
        members = new Dictionary<string, object>(propertiesByName.Count + byName.Count);
        foreach (NativeProperty property in Properties)
            members[property.Name] = property;
        foreach (NativeMethod method in Methods)
            members[method.Name] = method;
    }

    /// <summary>For an enum's type: the names of its values in order (by value), which completion keeps; null otherwise.</summary>
    public IReadOnlyList<string>? EnumOrder { get; init; }

    /// <summary>Says why a name isn't a member, when there is more to say than that it isn't; null otherwise.</summary>
    public Func<string, string?>? Missing { get; init; }

    /// <summary>For the members of a .NET object's type: that type, which type hints match on; null otherwise.</summary>
    public Type? ClrType { get; init; }

    /// <summary>
    /// For an object's type read from a host description, which has no <see cref="ClrType"/>: the
    /// names of the types it derives from or implements, so a hint naming one of them fits.
    /// </summary>
    public IReadOnlyList<string> Bases { get; init; } = [];

    /// <summary>As used in messages: "List", "String", "Random".</summary>
    public string Name { get; }

    public string Documentation { get; }

    public IReadOnlyList<NativeMethod> Methods { get; }

    /// <summary>Values read by name, such as Math.PI.</summary>
    public IReadOnlyList<NativeProperty> Properties { get; }

    public NativeMethod? Find(string name) => byName.GetValueOrDefault(name);

    public NativeProperty? FindProperty(string name) => propertiesByName.GetValueOrDefault(name);

    /// <summary>Whether the type has a method or a property of that name.</summary>
    public bool Has(string name) => Find(name) != null || FindProperty(name) != null;

    public SmoltObject Get(SmoltObject self, Token name, Interpreter? interpreter = null)
    {
        if (members.TryGetValue(name.Lexeme, out object? member))
        {
            if (member is NativeMethod method)
                return new SmoltObject(method.Bind(self));

            if (interpreter != null)
                return ((NativeProperty)member).Get(interpreter, self);
        }

        throw new RuntimeError(
            name,
            Missing?.Invoke(name.Lexeme)
                ?? (
                    SpelledAs(name.Lexeme) is { } spelled
                        ? $"{Name} has no '{name.Lexeme}': it's spelled '{spelled}'."
                        : $"{Name} has no '{name.Lexeme}'."
                )
        )
        {
            Kind = ErrorKinds.Member,
        };
    }

    /// <summary>
    /// The member a name means when it differs only in case, as .NET's HashData does from the
    /// hashData scripts call it by; null when there is none.
    /// </summary>
    public string? SpelledAs(string name) =>
        Methods
            .Select(m => m.Name)
            .Concat(Properties.Select(p => p.Name))
            .FirstOrDefault(member =>
                string.Equals(member, name, StringComparison.OrdinalIgnoreCase)
            );
}

/// <summary>Argument helpers for native methods. Errors have no token; the interpreter adds the call's.</summary>
internal static class Native
{
    /// <summary>A whole number, as used for positions and counts.</summary>
    public static int Whole(SmoltObject value, string what)
    {
        double number = value.GetNumber();
        if (!value.IsWhole)
            throw new RuntimeError($"The {what} must be a whole number, not {value}.");
        if (number < int.MinValue || number > int.MaxValue)
            throw new RuntimeError(
                $"The {what} must be a whole number from {int.MinValue} to {int.MaxValue}, not {value}."
            );

        return (int)number;
    }

    /// <summary>A position from 0 to count inclusive, as used for slices and inserts.</summary>
    public static int Position(SmoltObject value, int count, string what)
    {
        int position = Whole(value, what);
        if (position < 0 || position > count)
            throw new RuntimeError($"The {what} {position} is out of range (0 to {count}).")
            {
                Kind = ErrorKinds.Index,
            };

        return position;
    }

    /// <summary>
    /// The start and end of a slice from its optional arguments, as Python takes them: a negative
    /// position counts from the end, a position past either end stops there, and an end before the
    /// start gives nothing.
    /// </summary>
    public static (int Start, int End) Range(SmoltObject[] arguments, int count)
    {
        int start = arguments.Length > 0 ? Clamp(arguments[0], count, "start") : 0;
        int end = arguments.Length > 1 ? Clamp(arguments[1], count, "end") : count;
        return (start, Math.Max(start, end));
    }

    private static int Clamp(SmoltObject value, int count, string what)
    {
        int position = Whole(value, what);
        return Math.Clamp(position < 0 ? position + count : position, 0, count);
    }

    /// <summary>
    /// Calls a function passed to a native method with one argument, as map, filter and the like
    /// do for each item, checking it takes one: a function written in Smolt gets the argument
    /// straight in its scope, as a call in a script does, with no array.
    /// </summary>
    public static SmoltObject Callback(
        Interpreter interpreter,
        SmoltObject function,
        string method,
        SmoltObject argument
    )
    {
        ISmoltCallable callable = Checked(function, method, 1);
        if (callable is IScriptCallable script && script.NewScope() is { } scope)
        {
            scope.Values[0] = argument;
            return script.Run(interpreter, scope, 1);
        }

        return callable.Call(interpreter, [argument]);
    }

    /// <summary>The same with two arguments, as reduce and sort call it.</summary>
    public static SmoltObject Callback(
        Interpreter interpreter,
        SmoltObject function,
        string method,
        SmoltObject first,
        SmoltObject second
    )
    {
        ISmoltCallable callable = Checked(function, method, 2);
        if (callable is IScriptCallable script && script.NewScope() is { } scope)
        {
            scope.Values[0] = first;
            scope.Values[1] = second;
            return script.Run(interpreter, scope, 2);
        }

        return callable.Call(interpreter, [first, second]);
    }

    /// <summary>The function, once it is known to take that many arguments.</summary>
    private static ISmoltCallable Checked(SmoltObject function, string method, int count)
    {
        ISmoltCallable callable = function.AsCallable()
            ?? throw new RuntimeError($"{method} expects a function but got {function.Described}.")
            {
                Kind = ErrorKinds.Type,
            };

        if (
            callable.Arity != ISmoltCallable.Variadic
            && (count < callable.MinArity || count > callable.Arity)
        )
        {
            string parameters = count == 1 ? "1 parameter" : $"{count} parameters";
            throw new RuntimeError(
                $"The function given to {method} must take {parameters}, but it takes {callable.Arity}."
            );
        }

        return callable;
    }

    /// <summary>The items of a list or set.</summary>
    public static IEnumerable<SmoltObject> Items(SmoltObject value, string method) =>
        value.AsList()?.Items as IEnumerable<SmoltObject>
        ?? value.AsSet()?.Items
        ?? throw new RuntimeError($"{method} expects a list or a set but got {value.Described}.")
        {
            Kind = ErrorKinds.Type,
        };
}
