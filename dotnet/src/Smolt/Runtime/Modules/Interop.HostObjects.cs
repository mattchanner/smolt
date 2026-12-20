using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Smolt.Runtime;

// A script's map, or an instance's fields, made into an object of the host's own class or record,
// so a host can take a rule's result as its own type: Call<Decision>("discount", order).
internal static partial class Interop
{
    /// <summary>
    /// Whether a map or instance may become a new object of the type: a concrete class or struct
    /// of the host's, not a collection, delegate, date, or a type of .NET's or Smolt's own.
    /// </summary>
    internal static bool IsBuildable(Type type) =>
        !type.IsAbstract
        && !type.IsInterface
        && !type.IsPrimitive
        && !type.IsEnum
        && !type.IsArray
        && !type.IsPointer
        && !type.IsByRefLike
        && !type.ContainsGenericParameters
        && !typeof(Delegate).IsAssignableFrom(type)
        && !typeof(IEnumerable).IsAssignableFrom(type)
        && !Dates.Is(type)
        && type.Assembly != typeof(object).Assembly
        && type.Assembly != typeof(Interop).Assembly
        && type.Assembly != typeof(Smolt.Modules.SmoltModuleAttribute).Assembly;

    /// <summary>A map's string keys with their values, matched without regard to case.</summary>
    private static Dictionary<string, SmoltObject> ValuesOf(SmoltMap map)
    {
        Dictionary<string, SmoltObject> values = new(StringComparer.OrdinalIgnoreCase);
        foreach ((SmoltObject key, SmoltObject item) in map.Entries)
            if (key.AsString() is { } name)
                values.TryAdd(name, item);
        return values;
    }

    /// <summary>An instance's fields, leaving out private ones.</summary>
    private static Dictionary<string, SmoltObject> ValuesOf(SmoltInstance instance)
    {
        Dictionary<string, SmoltObject> values = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, SmoltObject item) in instance.Fields)
            if (!Interpreter.IsPrivateName(name))
                values.TryAdd(name, item);
        return values;
    }

    /// <summary>
    /// A new object of the type from the values: through the public constructor with the most
    /// parameters that the values can fill (a parameter with a default may be left out), then any
    /// public settable or init property a value is left for. A value converts as an argument
    /// does, so records nest. A map's key the type has no place for is an error, as it is never
    /// what the script meant (<paramref name="strict"/>); an instance's other fields are left.
    /// </summary>
    private static object Build(
        Dictionary<string, SmoltObject> values,
        Type target,
        string what,
        Interpreter? interpreter,
        bool strict
    )
    {
        using Nesting level = Nesting.Enter(ToDotNet);
        what = what.Trim('\'');
        // A key no constructor or settable property takes is a mistake, however the rest go.
        if (strict && HostShape.Of(target) is { } shape)
            foreach (string key in values.Keys)
                if (!shape.Takes(key))
                    throw new ItemMismatch(shape.UnknownKeyMessage(key));

        ConstructorInfo? chosen = null;
        string? lacking = null;
        foreach (
            ConstructorInfo constructor in target
                .GetConstructors()
                .OrderByDescending(c => c.GetParameters().Length)
        )
        {
            ParameterInfo? missing = constructor
                .GetParameters()
                .FirstOrDefault(p =>
                    p.Name == null || !values.ContainsKey(p.Name) && !p.HasDefaultValue
                );
            if (missing == null)
            {
                chosen = constructor;
                break;
            }

            lacking ??= missing.Name is { } name ? NativeModules.CamelCase(name) : null;
        }

        if (chosen == null && !target.IsValueType)
            throw new ItemMismatch($"no '{lacking}' was given for {target.Name}.");

        if (strict)
            CheckAllTaken(values, target, chosen, lacking);

        HashSet<string> used = new(StringComparer.OrdinalIgnoreCase);
        object instance;
        if (chosen == null)
            instance = Activator.CreateInstance(target)!;
        else
        {
            ParameterInfo[] parameters = chosen.GetParameters();
            object?[] arguments = new object?[parameters.Length];
            for (int i = 0; i < parameters.Length; i++)
            {
                ParameterInfo parameter = parameters[i];
                if (values.TryGetValue(parameter.Name!, out SmoltObject value))
                {
                    arguments[i] = ItemOf(
                        value,
                        parameter.ParameterType,
                        $"{what}.{NativeModules.CamelCase(parameter.Name!)}",
                        interpreter
                    );
                    used.Add(parameter.Name!);
                }
                else
                    arguments[i] = parameter.DefaultValue
                        ?? (
                            parameter.ParameterType.IsValueType
                                ? Activator.CreateInstance(parameter.ParameterType)
                                : null
                        );
            }

            instance = Construct(chosen, arguments, target, what);
        }

        foreach (
            PropertyInfo property in target.GetProperties(
                BindingFlags.Public | BindingFlags.Instance
            )
        )
        {
            if (
                property.SetMethod is not { IsPublic: true }
                || property.GetIndexParameters().Length > 0
                || used.Contains(property.Name)
            )
                continue;

            if (values.TryGetValue(property.Name, out SmoltObject value))
                property.SetValue(
                    instance,
                    ItemOf(
                        value,
                        property.PropertyType,
                        $"{what}.{NativeModules.CamelCase(property.Name)}",
                        interpreter
                    )
                );
            else if (property.IsDefined(typeof(RequiredMemberAttribute), inherit: false))
                throw new ItemMismatch(
                    $"no '{NativeModules.CamelCase(property.Name)}' was given for {target.Name}."
                );
        }

        return instance;
    }

    /// <summary>
    /// Throws for the first key neither the chosen constructor nor a settable property takes (so
    /// only a constructor that wasn't chosen does), saying what that constructor lacked, so no key
    /// is ever dropped silently.
    /// </summary>
    private static void CheckAllTaken(
        Dictionary<string, SmoltObject> values,
        Type target,
        ConstructorInfo? chosen,
        string? lacking
    )
    {
        HashSet<string> places = new(StringComparer.OrdinalIgnoreCase);
        foreach (ParameterInfo parameter in chosen?.GetParameters() ?? [])
            if (parameter.Name != null)
                places.Add(parameter.Name);
        foreach (
            PropertyInfo property in target.GetProperties(
                BindingFlags.Public | BindingFlags.Instance
            )
        )
            if (
                property.SetMethod is { IsPublic: true }
                && property.GetIndexParameters().Length == 0
            )
                places.Add(property.Name);

        foreach (string key in values.Keys)
            if (!places.Contains(key))
                throw new ItemMismatch(
                    lacking != null
                        ? $"no '{lacking}' was given for {target.Name}."
                        : $"{target.Name} has no constructor that takes '{key}' with the other keys given."
                );
    }

    private static object Construct(
        ConstructorInfo constructor,
        object?[] arguments,
        Type target,
        string what
    )
    {
        try
        {
            return constructor.Invoke(BindingFlags.DoNotWrapExceptions, null, arguments, null);
        }
        catch (Exception e) when (e is not RuntimeError)
        {
            throw new ItemMismatch($"{target.Name} refused {what}: {e.Message}");
        }
    }
}
