namespace Smolt.Runtime;

public static partial class Library
{
    /// <summary>The methods of a .NET enum value.</summary>
    public static NativeType Enum { get; } = new("Enum", "A value of a .NET enum, such as Status.Shipped. It prints as its name, and == is true only for the same value of the same enum.",
    [
        Method("has", "For a flags enum: true when the value includes the flag, as access.has(Access.Write). A flag can also be given by name.", ResultKind.Bool,
            (_, e, a) => Bool(HasFlag(e.AsEnum()!, a[0])), "has(flag)")
    ]);

    private static bool HasFlag(System.Enum value, SmoltObject flag)
    {
        System.Type type = value.GetType();
        if (!type.IsDefined(typeof(FlagsAttribute), false))
            throw new RuntimeError($"has is for flags enums, and {type.Name} isn't one.");

        System.Enum other = flag.AsEnum() is { } given && given.GetType() == type
            ? given
            : flag.AsString() is { } name && Interop.EnumByName(type, name) is { } named
                ? named
                : throw new RuntimeError($"has expects a {type.Name} but got {(flag.AsEnum() is { } wrong ? wrong.GetType().Name : flag.TypeName)}.");

        return value.HasFlag(other);
    }

    /// <summary>A .NET enum type's values by name, and values() listing them.</summary>
    internal static NativeType EnumType(System.Type type, string name)
    {
        List<NativeProperty> values = System.Enum.GetNames(type)
            .Select(n => new NativeProperty(n, n, "", ResultKind.Unknown, (_, _) => new SmoltObject((System.Enum)System.Enum.Parse(type, n))))
            .ToList();

        NativeMethod list = Method("values", $"Returns the values of {name}, in order.", ResultKind.List,
            (_, _, _) => ListOf(System.Enum.GetValues(type).Cast<System.Enum>().Select(v => new SmoltObject(v))), "values()");
        NativeMethod parse = Method("parse", $"Returns the value of {name} with that name (ignoring case), or nil if there is none.", ResultKind.Unknown,
            (_, _, a) => Interop.EnumByName(type, a[0].GetString()) is { } value ? new SmoltObject(value) : SmoltObject.Nil, "parse(name)");

        return new NativeType(name, $"The .NET enum {type.Name}.", [list, parse], values);
    }
}
