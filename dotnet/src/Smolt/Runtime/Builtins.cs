using Smolt.StandardLibrary;

namespace Smolt.Runtime;

/// <summary>A global defined by the interpreter rather than by the script.</summary>
/// <param name="Signature">The first signature, or the name for a value such as Math.</param>
public sealed record Builtin(string Name, string Signature, string Documentation, SmoltObject Value)
{
    /// <summary>For a global function from the standard library: its signatures and result.</summary>
    public NativeMethod? Function { get; init; }

    /// <summary>For a module such as Math, Random or File: its functions and values.</summary>
    public NativeType? Module { get; init; }

    public static Builtin For(NativeMethod function) =>
        new(
            function.Name,
            function.Signatures[0],
            function.Documentation,
            new SmoltObject(function.Bind(SmoltObject.Nil))
        )
        {
            Function = function,
        };

    public static Builtin For(NativeType module) =>
        new(
            module.Name,
            module.Name,
            module.Documentation,
            new SmoltObject(new SmoltModule(module))
        )
        {
            Module = module,
        };

    /// <summary>
    /// A .NET type the host added: its static members complete like a module's, and its
    /// constructors are its function, whose result completes as an instance.
    /// </summary>
    public static Builtin ForType(HostType type) =>
        new(
            type.Name,
            type.Constructor?.Signatures[0] ?? type.Name,
            type.Constructor?.Documentation ?? type.Statics.Documentation,
            new SmoltObject(type)
        )
        {
            Function = type.Constructor,
            Module = type.Statics,
            Type = type,
        };

    /// <summary>For a .NET type the host added with AddType.</summary>
    public HostType? Type { get; init; }

    private readonly NativeType? objectType;
    private readonly Lazy<NativeType>? instances;

    /// <summary>For a .NET object the host set as a global: its members. Given when read from a host description.</summary>
    public NativeType? ObjectType
    {
        get => objectType ?? Value.AsNative()?.Type;
        init => objectType = value;
    }

    /// <summary>
    /// For a type the host added: what a value of it has, an instance's members or, for an enum,
    /// its values' name, value and has. Given as <see cref="InstancesOf"/> when read from a host description.
    /// </summary>
    public NativeType? Instances => instances?.Value ?? (Type is { } type ? ValuesOf(type) : null);

    /// <summary>Sets <see cref="Instances"/>, made when first asked for.</summary>
    public Lazy<NativeType>? InstancesOf
    {
        get => instances;
        init => instances = value;
    }

    internal static NativeType ValuesOf(HostType type) =>
        type.ClrType.IsEnum ? Library.EnumValues(type.ClrType, type.Name) : type.Instances;

    /// <summary>A module made from an object: its instance members, called on it.</summary>
    public static Builtin ForInstance(NativeType module, object instance) =>
        new(
            module.Name,
            module.Name,
            module.Documentation,
            new SmoltObject(new SmoltModule(module, instance))
        )
        {
            Module = module,
        };
}

/// <summary>The globals every program starts with. Used by the interpreter and by tooling.</summary>
public static class Builtins
{
    public static IReadOnlyList<Builtin> All { get; } =
    [
        new(
            "clock",
            "clock()",
            "Returns the number of seconds since 1 January 1970 (UTC), with a fractional part.",
            new SmoltObject(new Clock())
        ),
        Builtin.For(Library.Print),
        Builtin.For(Library.Str),
        Builtin.For(Library.Num),
        Builtin.For(Library.Char),
        Builtin.For(Library.Type),
        Builtin.For(Library.Input),
        Builtin.For(Library.NewSet),
        Builtin.For(Library.NewMap),
        Builtin.For(Library.Range),
        Builtin.For(Library.Help),
        Builtin.For(Library.Dir),
        Builtin.For(Library.Assert),
        Builtin.For(Library.Sleep),
        Builtin.ForType(new HostType(typeof(ErrorValue), "Error")),
        Builtin.For(NativeModules.TypeOfModule(typeof(MathModule))),
        Builtin.For(NativeModules.TypeOfModule(typeof(RandomModule))),
        Builtin.For(NativeModules.TypeOfModule(typeof(FileModule))),
        Builtin.For(NativeModules.TypeOfModule(typeof(DirModule))),
        Builtin.For(NativeModules.TypeOfModule(typeof(PathModule))),
        Builtin.For(NativeModules.TypeOfModule(typeof(JsonModule))),
        Builtin.For(NativeModules.TypeOfModule(typeof(CsvModule))),
        Builtin.For(NativeModules.TypeOfModule(typeof(HashModule))),
        Builtin.For(NativeModules.TypeOfModule(typeof(RegexModule))),
        Builtin.For(NativeModules.TypeOfModule(typeof(EnvModule))),
        Builtin.For(NativeModules.TypeOfModule(typeof(ShellModule))),
        Builtin.For(NativeModules.TypeOfModule(typeof(HttpModule))),
        Builtin.For(NativeModules.TypeOfModule(typeof(OAuthModule))),
        Builtin.For(NativeModules.TypeOfModule(typeof(DateModule))),
        Builtin.For(NativeModules.TypeOfModule(typeof(BytesModule))),
        Builtin.For(NativeModules.TypeOfModule(typeof(CompressModule))),
        Builtin.For(NativeModules.TypeOfModule(typeof(LogModule))),
    ];

    public static Builtin? Find(string name) => All.FirstOrDefault(b => b.Name == name);

    /// <summary>
    /// The built-ins that reach nothing outside the script: the functions (print writes only to the
    /// output the host gave), Math, Random, Path, Json, Csv, Hash,
    /// Regex, Date, Bytes, Compress and Log (whose messages go where the host says). Left out are File, Dir, Env, Http, OAuth, which reach files, the environment and
    /// the network, and input, which reads the console.
    /// </summary>
    public static IReadOnlyList<string> Safe { get; } =
    [
        "print",
        "clock",
        "str",
        "num",
        "char",
        "type",
        "Set",
        "Map",
        "range",
        "help",
        "dir",
        "assert",
        "sleep",
        "Error",
        "Math",
        "Random",
        "Path",
        "Json",
        "Csv",
        "Hash",
        "Regex",
        "Date",
        "Bytes",
        "Compress",
        "Log",
    ];

    /// <summary>True when a global still holds the built-in it started with.</summary>
    public static bool IsBuiltin(string name, SmoltObject value) =>
        Find(name) is { } builtin && builtin.Value.IsSameAs(value);
}
