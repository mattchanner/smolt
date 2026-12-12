namespace Smolt.Runtime;

/// <summary>
/// A .NET type the host added with SmoltLang.AddType: calling it calls a public constructor,
/// picked by the arguments; its public static members are read through it (Discount.none); and
/// 'value is Discount' and a match pattern 'Discount d' test for it. A value of the type is a
/// <see cref="NativeObject"/>, as any .NET object a script is given.
/// </summary>
public sealed class HostType : ISmoltCallable
{
    public HostType(Type type, string name)
    {
        ClrType = type;
        Name = name;
        Statics = NativeModules.TypeOfStatics(type, name);
        Constructor = NativeModules.ConstructorOf(type, name);
    }

    /// <summary>The .NET type.</summary>
    public Type ClrType { get; }

    /// <summary>The name scripts use.</summary>
    public string Name { get; }

    /// <summary>The public static methods, properties and fields, read as Name.member.</summary>
    public NativeType Statics { get; }

    /// <summary>The public constructors as one function; null when there are none (an abstract or static class).</summary>
    public NativeMethod? Constructor { get; }

    /// <summary>The members of an instance, which the editor completes after a constructor call.</summary>
    public NativeType Instances => NativeModules.TypeOfObject(ClrType);

    public int Arity => ISmoltCallable.Variadic;

    public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments)
    {
        if (Constructor != null)
            return Constructor.Invoke(interpreter, SmoltObject.Nil, arguments);

        if (ClrType.IsEnum)
            throw new RuntimeError($"{Name} is an enum: use one of its values, as {Name}.{Enum.GetNames(ClrType).FirstOrDefault() ?? "value"}.");

        // A struct can always be made with no arguments, though it declares no such constructor.
        if (ClrType.IsValueType && arguments.Length == 0)
            return Interop.FromClr(Activator.CreateInstance(ClrType));

        throw new RuntimeError($"{Name} can't be created by a script: it has no public constructor.");
    }

    /// <summary>Whether a value is of this type, or of a type that derives from it.</summary>
    public bool Has(SmoltObject value) =>
        value.AsNative() is { } native ? ClrType.IsInstanceOfType(native.Value) : value.AsEnum()?.GetType() == ClrType;

    public override string ToString() => ClrType.IsEnum ? $"<enum {Name}>" : $"<class {Name}>";
}
