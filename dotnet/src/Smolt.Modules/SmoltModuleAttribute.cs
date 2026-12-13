namespace Smolt.Modules;

/// <summary>
/// Makes a class a Smolt module. Its public static methods become the module's functions,
/// named in camelCase (<c>ReadAll</c> becomes <c>readAll</c>), and its public static
/// properties and fields its values. Scripts use them as <c>Name.function(...)</c>.
/// </summary>
/// <remarks>
/// Parameters and results are plain .NET values: numbers (double, int, long and the other
/// number types), string, bool, null for nil, <see cref="IList{T}"/> of object for a list,
/// <see cref="IDictionary{TKey, TValue}"/> of string to object for a map, and object for any
/// Smolt value. Lists and maps passed in are the script's own, so changes to them are seen
/// by the script. A result of any other type becomes an object whose public properties and
/// methods the script can use, again in camelCase, and which can be passed back in.
/// A first parameter of type <see cref="IScriptContext"/> is filled in by Smolt and is not
/// an argument. Optional parameters may be left out. Throw <see cref="ScriptError"/> to
/// report a problem to the script.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SmoltModuleAttribute(string name) : Attribute
{
    /// <summary>The name scripts use for the module, such as "Json".</summary>
    public string Name { get; } = name;
}

/// <summary>Documentation for a module, function or value, shown by the editor on hover and in completion.</summary>
[AttributeUsage(
    AttributeTargets.Class
        | AttributeTargets.Method
        | AttributeTargets.Property
        | AttributeTargets.Field
)]
public sealed class DocAttribute(string text) : Attribute
{
    public string Text { get; } = text;
}

/// <summary>An error a module function reports to the script, which can catch it.</summary>
public class ScriptError(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// Makes a static method whose only parameter is the <see cref="IScriptContext"/> read as a
/// value, as a property is: <c>Env.args</c> rather than <c>Env.args()</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ValueAttribute : Attribute;
