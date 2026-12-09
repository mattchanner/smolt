using System.Globalization;
using System.Reflection;
using Smolt.Parser;

namespace Smolt.Runtime;

/// <summary>
/// Exposes the public static methods of a .NET type to Smolt, renamed to camelCase
/// (e.g. System.Math.Sqrt becomes Math.sqrt), and its public static number,
/// string and bool fields under their own names (Math.PI).
/// </summary>
public class SmoltNativeInstance
{
    // name -> arity -> function. Overloads with different arities are all exposed.
    private readonly Dictionary<string, Dictionary<int, SmoltNativeFunction>> functions = new();
    private readonly Dictionary<string, SmoltObject> constants = new();

    public SmoltNativeInstance(Type libraryType, string? name = null)
    {
        Name = name ?? libraryType.Name;

        MethodInfo[] staticMethods = libraryType.GetMethods(BindingFlags.Static | BindingFlags.Public);
        foreach (MethodInfo method in staticMethods)
        {
            if (!SmoltNativeFunction.IsSupported(method))
                continue;

            string camelCase = char.ToLowerInvariant(method.Name[0]) + method.Name[1..];
            if (!functions.TryGetValue(camelCase, out var byArity))
                functions[camelCase] = byArity = new Dictionary<int, SmoltNativeFunction>();

            // Smolt numbers are doubles, so among overloads with the same arity prefer
            // the one whose parameters are all double.
            int arity = method.GetParameters().Length;
            if (byArity.ContainsKey(arity) && !AllDoubleParameters(method))
                continue;

            byArity[arity] = new SmoltNativeFunction(method);
        }

        foreach (FieldInfo field in libraryType.GetFields(BindingFlags.Static | BindingFlags.Public))
        {
            SmoltObject? value = field.GetValue(null) switch
            {
                double d => new SmoltObject(d),
                int i => new SmoltObject(i),
                string s => new SmoltObject(s),
                bool b => SmoltObject.FromBool(b),
                _ => null
            };

            if (value != null)
                constants[field.Name] = value;
        }
    }

    /// <summary>The name scripts use for the library, e.g. "Math".</summary>
    public string Name { get; }

    /// <summary>The library's functions and constants, for tooling.</summary>
    public IEnumerable<NativeMember> Members =>
        functions.Select(f => new NativeMember(
                f.Key,
                IsConstant: false,
                f.Value.OrderBy(o => o.Key).Select(o => $"{Name}.{f.Key}({string.Join(", ", o.Value.ParameterNames)})").ToList(),
                null))
            .Concat(constants.Select(c => new NativeMember(c.Key, IsConstant: true, [$"{Name}.{c.Key} = {c.Value}"], c.Value)))
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase);

    public NativeMember? FindMember(string memberName) => Members.FirstOrDefault(m => m.Name == memberName);

    public override string ToString() => $"<native {Name}>";

    private static bool AllDoubleParameters(MethodInfo method) =>
        method.GetParameters().All(p => p.ParameterType == typeof(double));

    public SmoltObject Get(Token name)
    {
        if (constants.TryGetValue(name.Lexeme, out SmoltObject? constant))
            return constant;

        if (!functions.TryGetValue(name.Lexeme, out var byArity))
            throw new RuntimeError(name, $"Undefined property '{name.Lexeme}'.");

        return byArity.Count == 1
            ? new SmoltObject(byArity.Values.First())
            : new SmoltObject(new OverloadSet(byArity));
    }

    private sealed class OverloadSet(Dictionary<int, SmoltNativeFunction> byArity) : ISmoltCallable
    {
        public int Arity => ISmoltCallable.Variadic;

        public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments) =>
            byArity.TryGetValue(arguments.Length, out SmoltNativeFunction? function)
                ? function.Call(interpreter, arguments)
                : throw new RuntimeError(
                    $"Expected {string.Join(" or ", byArity.Keys.Order())} arguments but got {arguments.Length}.");

        public override string ToString() => "<native fn>";
    }
}

public class SmoltNativeFunction(MethodInfo method) : ISmoltCallable
{
    private static readonly HashSet<Type> SupportedTypes =
        [typeof(double), typeof(int), typeof(long), typeof(string), typeof(bool)];

    private readonly ParameterInfo[] parameters = method.GetParameters();

    public static bool IsSupported(MethodInfo method) =>
        !method.IsGenericMethodDefinition
        && method.GetParameters().All(p => SupportedTypes.Contains(p.ParameterType))
        && (method.ReturnType == typeof(void) || SupportedTypes.Contains(method.ReturnType));

    public int Arity => parameters.Length;

    public IEnumerable<string> ParameterNames => parameters.Select(p => p.Name ?? "arg");

    public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments)
    {
        object?[] coerced = new object?[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
            coerced[i] = Coerce(arguments[i], parameters[i].ParameterType);

        object? result;
        try
        {
            result = method.Invoke(null, BindingFlags.Default, null, coerced, CultureInfo.InvariantCulture);
        }
        catch (TargetInvocationException e) when (e.InnerException != null)
        {
            throw new RuntimeError($"{method.DeclaringType?.Name}.{method.Name} failed: {e.InnerException.Message}");
        }

        return result switch
        {
            null => SmoltObject.Nil,
            double d => new SmoltObject(d),
            int i => new SmoltObject(i),
            long l => new SmoltObject(l),
            string s => new SmoltObject(s),
            bool b => SmoltObject.FromBool(b),
            _ => throw new RuntimeError(
                $"Unable to convert function return type of {result.GetType().FullName} to a Smolt value.")
        };
    }

    private static object Coerce(SmoltObject arg, Type type)
    {
        if (type == typeof(double)) return arg.GetNumber();
        if (type == typeof(int)) return (int)arg.GetNumber();
        if (type == typeof(long)) return (long)arg.GetNumber();
        if (type == typeof(string)) return arg.GetString();
        if (type == typeof(bool)) return arg.GetBool();

        throw new RuntimeError($"Could not convert argument of type {arg.SmoltType} to {type.FullName}.");
    }

    public override string ToString() => "<native fn>";
}

/// <param name="Signatures">One line per overload, e.g. "Math.round(a)", or "Math.PI = 3.14…" for constants.</param>
public record NativeMember(string Name, bool IsConstant, IReadOnlyList<string> Signatures, SmoltObject? Value);
