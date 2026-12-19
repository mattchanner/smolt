using System.Runtime.Loader;

namespace Smolt.Runtime;

/// <summary>
/// Keeps .NET reflection from scripts: a value that would let a script find and call any .NET
/// code (a <see cref="Type"/>, anything in System.Reflection, an
/// <see cref="AssemblyLoadContext"/>, an <see cref="AppDomain"/> or a runtime handle) is
/// refused on its way in, unless the script may import .NET namespaces
/// (<see cref="ImportPolicy.DotNet"/>) and so can reach anything already.
/// </summary>
internal static partial class Interop
{
    // Set while a host's values are converted for an interpreter that allows reflection, off
    // the script's run (SetGlobal, the arguments of a call into the script).
    [ThreadStatic]
    private static bool reflectionAllowed;

    /// <summary>Whether a value converted on this thread now may be a reflection object.</summary>
    private static bool MayReflect =>
        reflectionAllowed || Interpreter.Running?.Imports == ImportPolicy.DotNet;

    /// <summary>
    /// Lets the host's values converted on this thread, until disposed, be reflection objects
    /// when the interpreter allows .NET namespaces.
    /// </summary>
    internal static ReflectionScope ConvertingFor(Interpreter interpreter) =>
        new(interpreter.Imports == ImportPolicy.DotNet);

    internal readonly struct ReflectionScope : IDisposable
    {
        private readonly bool before;

        public ReflectionScope(bool allow)
        {
            before = reflectionAllowed;
            reflectionAllowed = before || allow;
        }

        public void Dispose() => reflectionAllowed = before;
    }

    /// <summary>
    /// The name a script is told for a type whose values reach reflection, the nearest public
    /// one (System.Reflection.MethodInfo for a method); null for any other type.
    /// </summary>
    internal static string? ReflectionName(Type type)
    {
        if (type.IsEnum)
            return null;

        if (typeof(Type).IsAssignableFrom(type))
            return "System.Type";

        if (
            type == typeof(RuntimeTypeHandle)
            || type == typeof(RuntimeMethodHandle)
            || type == typeof(RuntimeFieldHandle)
            || type == typeof(ModuleHandle)
        )
            return type.FullName;

        for (Type? at = type; at != null; at = at.BaseType)
        {
            if (
                at == typeof(AppDomain)
                || at == typeof(AssemblyLoadContext)
                || at.Namespace == "System.Reflection"
                || at.Namespace?.StartsWith("System.Reflection.", StringComparison.Ordinal) == true
            )
                return PublicName(type);
        }

        return null;
    }

    private static string PublicName(Type type)
    {
        Type shown = type;
        while (!(shown.IsPublic || shown.IsNestedPublic) && shown.BaseType != null)
            shown = shown.BaseType;
        return shown.FullName ?? shown.Name;
    }

    /// <summary>What a script, or the host, is told when a value would give it reflection.</summary>
    internal static string ReflectionRefusal(string name) =>
        $"A script can't be given a {name}: it would reach .NET reflection, which only ImportPolicy.DotNet allows.";

    /// <summary>The converter for a reflection type: the object, when reflection is allowed then.</summary>
    private static Func<object, SmoltObject> ReflectionConverter(Type type, string name)
    {
        Func<object, SmoltObject> native = NativeObjectOf(type);
        return value =>
            MayReflect
                ? native(value)
                : throw new RuntimeError(ReflectionRefusal(name)) { Kind = ErrorKinds.Refused };
    }
}
