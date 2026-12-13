using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using Smolt.Modules;

namespace Smolt.Runtime;

/// <summary>
/// The .NET namespaces a script imports with 'import dotnet "System.Text" as text;', when its host
/// allows them (<see cref="ImportPolicy.DotNet"/>). A namespace is a module whose members are its
/// public types, each used as a type the host added with SmoltLang.AddType is: called to construct
/// one, read for its statics, and named by 'is', match patterns and hints.
/// </summary>
/// <remarks>
/// <para>
/// A namespace's types are found in the assemblies already loaded into the process and in the shared
/// framework the process runs on (the folder System.Private.CoreLib was loaded from). The framework
/// is indexed once by reading each assembly's metadata, without loading it, and only the assemblies
/// that define a namespace's types are loaded when that namespace is first imported. Other shared
/// frameworks, such as ASP.NET Core's, count only when the host has loaded them.
/// </para>
/// <para>
/// Only top-level public types that aren't generic are included: scripts don't write type arguments,
/// so a generic type is reached only when the host closes it and adds it with AddType. Ref structs,
/// which can't be boxed, are left out too.
/// </para>
/// <para>
/// Each namespace is built once and rebuilt only when the process loads another assembly; each
/// type's constructors and statics are reflected the first time something asks for them.
/// </para>
/// </remarks>
public static class DotNetNamespaces
{
    private sealed record Entry(int Version, NativeType? Module, List<Type> Types);

    private static readonly Lazy<Dictionary<string, List<string>>> Framework = new(IndexFramework);
    private static readonly ConditionalWeakTable<Assembly, ILookup<string, Type>> Exported = new();
    private static readonly ConcurrentDictionary<Type, HostType> HostTypes = new();
    private static readonly ConcurrentDictionary<string, Entry> Found = new(StringComparer.Ordinal);
    private static int version;

    static DotNetNamespaces()
    {
        AppDomain.CurrentDomain.AssemblyLoad += (_, _) => Interlocked.Increment(ref version);
    }

    /// <summary>
    /// The namespace as a module, its types as members by their .NET names; null when no loaded or
    /// framework assembly has a public type in it.
    /// </summary>
    public static NativeType? Find(string name)
    {
        int current = Volatile.Read(ref version);
        if (Found.TryGetValue(name, out Entry? entry) && entry.Version == current)
            return entry.Module;

        (List<Type> types, HashSet<string> generic) = TypesIn(name);
        NativeType? module =
            types.Count == 0 ? null
            : entry?.Module is { } known && entry.Types.ToHashSet().SetEquals(types) ? known
            : Build(name, types, generic);

        // Loading the framework's assemblies for the namespace moved the version on.
        Found[name] = new Entry(Volatile.Read(ref version), module, types);
        return module;
    }

    /// <summary>What is wrong with importing a name as a namespace, or null when it is one.</summary>
    public static string? Problem(string name)
    {
        if (Find(name) != null)
            return null;

        int dot = name.LastIndexOf('.');
        if (dot > 0 && Find(name[..dot])?.FindProperty(name[(dot + 1)..]) != null)
            return $"'{name}' is a .NET type, not a namespace: import \"{name[..dot]}\" and use its {name[(dot + 1)..]}.";

        return $"There's no .NET namespace '{name}'.";
    }

    /// <summary>The type as scripts use it, under its own name, built once per type.</summary>
    public static HostType HostTypeOf(Type type) =>
        HostTypes.GetOrAdd(type, t => new HostType(t, t.Name));

    /// <summary>Whether a script can use a type from a namespace by its name.</summary>
    public static bool IsUsable(Type type) =>
        type.IsPublic
        && !type.IsGenericType
        && !type.IsByRefLike
        && !type.IsPointer
        && IsName(type.Name)
        && !type.IsDefined(typeof(CompilerGeneratedAttribute), false);

    private static bool IsName(string name) =>
        name.Length > 0
        && (char.IsAsciiLetter(name[0]) || name[0] == '_')
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    /// <param name="generic">The names of the namespace's generic types, which scripts can't use, for the error that says so.</param>
    private static NativeType Build(string name, List<Type> types, HashSet<string> generic) =>
        new(
            name,
            $"The .NET namespace {name}.",
            [],
            types.Select(type => new NativeProperty(
                type.Name,
                type.Name,
                Describe(type),
                ResultKind.Unknown,
                (_, _) => new SmoltObject(HostTypeOf(type))
            )
            {
                HostType = new Lazy<HostType>(() => HostTypeOf(type)),
            })
        )
        {
            Missing = member =>
                generic.Contains(member)
                    ? $"{name}.{member} is generic, and scripts can't give type arguments: the host can add one with them fixed, with AddType."
                    : null,
        };

    /// <summary>A type's [Doc] text, or what kind of .NET type it is.</summary>
    private static string Describe(Type type)
    {
        if (type.GetCustomAttribute<DocAttribute>()?.Text is { } text)
            return string.Join(
                " ",
                text.Split(
                    '\n',
                    StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries
                )
            );

        string kind =
            type.IsEnum ? "enum"
            : type.IsInterface ? "interface"
            : typeof(Delegate).IsAssignableFrom(type) ? "delegate"
            : type.IsValueType ? "struct"
            : "class";
        return $"The .NET {kind} {type.FullName}.";
    }

    /// <summary>
    /// The usable types of a namespace, from the framework's assemblies that define it and every
    /// loaded one, and the names of its generic types.
    /// </summary>
    private static (List<Type> Types, HashSet<string> Generic) TypesIn(string name)
    {
        foreach (string path in Framework.Value.GetValueOrDefault(name) ?? [])
        {
            try
            {
                Assembly.Load(AssemblyName.GetAssemblyName(path));
            }
            catch (Exception e)
                when (e is IOException or BadImageFormatException or FileLoadException)
            {
                // Not loadable here: its types are left out.
            }
        }

        HashSet<string> names = new(StringComparer.Ordinal),
            generic = new(StringComparer.Ordinal);
        List<Type> types = [];
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic)
                continue;

            foreach (Type type in Exported.GetValue(assembly, ExportedTypes)[name])
            {
                if (type.IsGenericTypeDefinition)
                    generic.Add(type.Name[..type.Name.IndexOf('`')]);
                // The first assembly with a type of a name wins, should two have one.
                else if (IsUsable(type) && names.Add(type.Name))
                    types.Add(type);
            }
        }

        generic.ExceptWith(names);
        return (types, generic);
    }

    private static ILookup<string, Type> ExportedTypes(Assembly assembly)
    {
        Type[] types;
        try
        {
            types = assembly.GetExportedTypes();
        }
        catch (Exception e)
            when (e
                    is NotSupportedException
                        or ReflectionTypeLoadException
                        or FileNotFoundException
                        or FileLoadException
                        or TypeLoadException
            )
        {
            types = [];
        }

        return types
            .Where(t =>
                t.IsPublic && (IsUsable(t) || t.IsGenericTypeDefinition && t.Name.Contains('`'))
            )
            .ToLookup(t => t.Namespace ?? "");
    }

    /// <summary>For each namespace with a public type in the shared framework, the assemblies that define its types.</summary>
    private static Dictionary<string, List<string>> IndexFramework()
    {
        Dictionary<string, List<string>> index = new(StringComparer.Ordinal);
        string? folder = Path.GetDirectoryName(typeof(object).Assembly.Location);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            return index;

        foreach (string path in Directory.EnumerateFiles(folder, "*.dll"))
        {
            try
            {
                using FileStream stream = File.OpenRead(path);
                using PEReader reader = new(stream);
                if (!reader.HasMetadata)
                    continue;

                MetadataReader metadata = reader.GetMetadataReader();
                if (!metadata.IsAssembly)
                    continue;

                HashSet<string> namespaces = [];
                foreach (TypeDefinitionHandle handle in metadata.TypeDefinitions)
                {
                    TypeDefinition type = metadata.GetTypeDefinition(handle);
                    if (
                        (type.Attributes & TypeAttributes.VisibilityMask) == TypeAttributes.Public
                        && !type.Namespace.IsNil
                    )
                        namespaces.Add(metadata.GetString(type.Namespace));
                }

                foreach (string name in namespaces)
                {
                    if (!index.TryGetValue(name, out List<string>? paths))
                        index[name] = paths = [];
                    paths.Add(path);
                }
            }
            catch (Exception e)
                when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
            {
                // Not an assembly that can be read: skipped.
            }
        }

        return index;
    }
}
