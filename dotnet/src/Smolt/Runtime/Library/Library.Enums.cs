namespace Smolt.Runtime;

public static partial class Library
{
    /// <summary>The methods of a .NET enum value.</summary>
    public static NativeType Enum { get; } =
        new(
            "Enum",
            "A value of a .NET enum, such as Status.Shipped. It prints as its name, and == is true only for the same value of the same enum.",
            [
                Method(
                    "has",
                    "For a flags enum: true when the value includes the flag, as access.has(Access.Write). A flag can also be given by name.",
                    ResultKind.Bool,
                    (_, e, a) => Bool(HasFlag(e.AsEnum()!, a[0])),
                    "has(flag)"
                ),
            ],
            [NameProperty, ValueProperty]
        );

    /// <summary>The members of a value of an enum a script declared.</summary>
    public static NativeType ScriptEnumValue { get; } =
        new(
            "Enum",
            "A member of an enum, such as Status.Shipped. It prints as its name, and == is true only for the same member of the same enum.",
            [],
            [NameProperty, ValueProperty]
        );

    /// <summary>What an enum a script declared has besides its members: Status.values() and Status.parse(name).</summary>
    public static NativeType ScriptEnumType { get; } =
        new(
            "Enum",
            "An enum: a set of named values.",
            [
                Method(
                    "values",
                    "Returns the enum's members, in the order they were declared.",
                    ResultKind.List,
                    (_, e, _) => ListOf(e.AsScriptEnum()!.Members),
                    "values()"
                ),
                Method(
                    "parse",
                    "Returns the member with that name (ignoring case), or nil if there is none.",
                    ResultKind.Unknown,
                    (_, e, a) => e.AsScriptEnum()!.Parse(a[0].GetString()) ?? SmoltObject.Nil,
                    "parse(name)"
                ),
            ]
        );

    private static NativeProperty NameProperty =>
        new(
            "name",
            "name",
            "The member's name, as a string: Status.Shipped.name is \"Shipped\".",
            ResultKind.String,
            (_, e) => new SmoltObject(e.AsScriptEnumMember()?.Name ?? e.AsEnum()!.ToString())
        );

    private static NativeProperty ValueProperty =>
        new(
            "value",
            "value",
            "The member's whole-number value: the one it was given, or one more than the member before it, starting at 0.",
            ResultKind.Number,
            (_, e) =>
                e.AsScriptEnumMember() is { } member
                    ? new SmoltObject(member.Value)
                    : new SmoltObject(
                        System.Convert.ToDecimal(
                            e.AsEnum()!,
                            System.Globalization.CultureInfo.InvariantCulture
                        )
                    )
        );

    private static bool HasFlag(System.Enum value, SmoltObject flag)
    {
        System.Type type = value.GetType();
        if (!type.IsDefined(typeof(FlagsAttribute), false))
            throw new RuntimeError($"has is for flags enums, and {type.Name} isn't one.");

        System.Enum other =
            flag.AsEnum() is { } given && given.GetType() == type ? given
            : flag.AsString() is { } name && Interop.EnumByName(type, name) is { } named ? named
            : throw new RuntimeError(
                $"has expects a {type.Name} but got {(flag.AsEnum() is { } wrong ? wrong.GetType().Name : flag.TypeName)}."
            )
            {
                Kind = ErrorKinds.Type,
            };

        return value.HasFlag(other);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<
        (System.Type, string),
        NativeType
    > enumValues = new();

    /// <summary>
    /// The members of a value of one .NET enum, as <see cref="Enum"/>, under the enum's name and
    /// with its <see cref="NativeType.ClrType"/>: what tooling types a hint naming the enum as.
    /// </summary>
    internal static NativeType EnumValues(System.Type type, string name) =>
        enumValues.GetOrAdd((type, name), key => new NativeType(
            key.Item2,
            Enum.Documentation,
            Enum.Methods,
            Enum.Properties
        )
        {
            ClrType = key.Item1,
        });

    /// <summary>A .NET enum type's values by name, and values() listing them.</summary>
    internal static NativeType EnumType(System.Type type, string name) =>
        EnumType(name, $"The .NET enum {type.Name}.", System.Enum.GetNames(type), type);

    /// <summary>
    /// An enum's values by name, values() and parse(name). For an enum read from a host
    /// description there is no .NET type: the members are the same for the editor, and can't run.
    /// </summary>
    internal static NativeType EnumType(
        string name,
        string documentation,
        IEnumerable<string> names,
        System.Type? type
    )
    {
        List<NativeProperty> values = names
            .Select(n => new NativeProperty(n, n, "", ResultKind.Unknown, (_, _) =>
                new SmoltObject((System.Enum)System.Enum.Parse(Runnable(type), n))
            ))
            .ToList();

        NativeMethod list = Method(
            "values",
            $"Returns the values of {name}, in order.",
            ResultKind.List,
            (_, _, _) =>
                ListOf(
                    System
                        .Enum.GetValues(Runnable(type))
                        .Cast<System.Enum>()
                        .Select(v => new SmoltObject(v))
                ),
            "values()"
        );
        NativeMethod parse = Method(
            "parse",
            $"Returns the value of {name} with that name (ignoring case), or nil if there is none.",
            ResultKind.Unknown,
            (_, _, a) =>
                Interop.EnumByName(Runnable(type), a[0].GetString()) is { } value
                    ? new SmoltObject(value)
                    : SmoltObject.Nil,
            "parse(name)"
        );

        return new NativeType(name, documentation, [list, parse], values)
        {
            EnumOrder = values.Select(v => v.Name).ToList(),
        };
    }

    /// <summary>The members of a value of an enum read from a host description: those of <see cref="Enum"/>, for the editor.</summary>
    internal static NativeType EnumValues(string name) =>
        new(name, Enum.Documentation, Enum.Methods, Enum.Properties);

    private static System.Type Runnable(System.Type? type) =>
        type ?? throw new RuntimeError(Tooling.HostDescription.OnlyDescribed);
}
