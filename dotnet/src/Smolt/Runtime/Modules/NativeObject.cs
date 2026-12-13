namespace Smolt.Runtime;

/// <summary>
/// A .NET object a module function returned, such as an HTTP response. The script reads its
/// public properties and calls its public methods, named in camelCase, and can pass it back
/// to module functions.
/// </summary>
public sealed class NativeObject(object value, NativeType type)
{
    public object Value { get; } = value;

    /// <summary>Its properties and methods.</summary>
    public NativeType Type { get; } = type;

    public SmoltObject Get(SmoltObject self, Parser.Token name, Interpreter interpreter) =>
        Type.Get(self, name, interpreter);

    /// <summary>The object's own ToString if it has one, otherwise its type's name in angle brackets.</summary>
    public override string ToString() =>
        Value.GetType().GetMethod(nameof(ToString), System.Type.EmptyTypes)?.DeclaringType
        == typeof(object)
            ? $"<{Type.Name}>"
            : Value.ToString() ?? $"<{Type.Name}>";
}
