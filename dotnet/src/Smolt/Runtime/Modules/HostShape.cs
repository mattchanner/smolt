using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Smolt.Modules;

namespace Smolt.Runtime;

/// <summary>One key a script may give when it makes a host's record or class from a map.</summary>
public sealed record HostKey(
    string Name,
    bool Required,
    string Documentation,
    string TypeText,
    HostShape? Shape
);

/// <summary>
/// What the editor knows of a host type a script builds from a map or hands a function to: the
/// keys of a buildable class or record (what <c>Interop.Build</c> reads), or the parameters of a
/// delegate.
/// </summary>
public sealed class HostShape
{
    private static readonly ConcurrentDictionary<Type, HostShape?> Shapes = new();

    private readonly Lazy<IReadOnlyList<HostKey>> keys;

    private HostShape(
        string typeName,
        Func<IReadOnlyList<HostKey>> keys,
        IReadOnlyList<Lazy<NativeType>?>? callback,
        Type? clrType = null
    )
    {
        TypeName = typeName;
        this.keys = new Lazy<IReadOnlyList<HostKey>>(keys);
        Callback = callback;
        ClrType = clrType;
    }

    /// <summary>"MonsterDefinition", or "function" for a delegate.</summary>
    public string TypeName { get; }

    /// <summary>The keys in the order a map is written, required first; empty unless buildable.</summary>
    public IReadOnlyList<HostKey> Keys => keys.Value;

    /// <summary>What each parameter of a delegate is, for the editor; null unless a delegate.</summary>
    public IReadOnlyList<Lazy<NativeType>?>? Callback { get; }

    /// <summary>The buildable .NET type, so a description can name it; null for a delegate or a described shape.</summary>
    internal Type? ClrType { get; }

    /// <summary>The shape of a buildable type or a delegate; null for anything else.</summary>
    public static HostShape? Of(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return Shapes.GetOrAdd(type, Make);
    }

    internal static HostShape Described(
        string typeName,
        Func<IReadOnlyList<HostKey>> keys,
        IReadOnlyList<Lazy<NativeType>?>? callback
    ) => new(typeName, keys, callback);

    /// <summary>The error for a key the type has no place for, listing those it has.</summary>
    public string UnknownKeyMessage(string key) =>
        $"{TypeName} has no '{key}'. Its keys: {string.Join(", ", Keys.Select(k => k.Name))}.";

    private static HostShape? Make(Type type)
    {
        if (typeof(Delegate).IsAssignableFrom(type))
        {
            MethodInfo? invoke = type.GetMethod("Invoke");
            if (invoke == null)
                return null;

            Lazy<NativeType>?[] parameters = invoke
                .GetParameters()
                .Select(p => NativeModules.ObjectTypeOf(p.ParameterType))
                .ToArray();
            return new HostShape("function", () => [], parameters);
        }

        return Interop.IsBuildable(type)
            ? new HostShape(type.Name, () => KeysOf(type), null, type)
            : null;
    }

    /// <summary>
    /// The keys <c>Interop.Build</c> accepts: the parameters of the constructor with the most,
    /// then public settable or init properties that aren't one of them. Required ones come first.
    /// </summary>
    internal static IReadOnlyList<HostKey> KeysOf(Type type)
    {
        List<HostKey> keys = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        ConstructorInfo? widest = type.GetConstructors()
            .OrderByDescending(c => c.GetParameters().Length)
            .FirstOrDefault();
        foreach (ParameterInfo parameter in widest?.GetParameters() ?? [])
        {
            if (parameter.Name == null || !seen.Add(parameter.Name))
                continue;

            PropertyInfo? property = type.GetProperty(
                parameter.Name,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase
            );
            string doc = property != null ? NativeModules.DocOf(property) : "";
            keys.Add(Key(parameter.Name, !parameter.HasDefaultValue, doc, parameter.ParameterType));
        }

        foreach (
            PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
        )
        {
            if (
                property.SetMethod is not { IsPublic: true }
                || property.GetIndexParameters().Length > 0
                || !seen.Add(property.Name)
            )
                continue;

            keys.Add(
                Key(
                    property.Name,
                    property.IsDefined(typeof(RequiredMemberAttribute), inherit: false),
                    NativeModules.DocOf(property),
                    property.PropertyType
                )
            );
        }

        return keys.Where(k => k.Required).Concat(keys.Where(k => !k.Required)).ToList();
    }

    private static HostKey Key(string name, bool required, string doc, Type type) =>
        new(NativeModules.CamelCase(name), required, doc, TypeText(type), Of(type));

    private static string TypeText(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (typeof(Delegate).IsAssignableFrom(type))
            return "function";

        return Interop.KindOf(type) switch
        {
            ResultKind.Bool => "boolean",
            ResultKind.Number => "number",
            ResultKind.String => "string",
            ResultKind.List => "list",
            ResultKind.Set => "set",
            ResultKind.Map => "map",
            _ => type.Name,
        };
    }
}
