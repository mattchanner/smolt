using Lox.Parser;

namespace Lox.Runtime;

/// <summary>A built-in namespace of functions, such as Random or File.</summary>
public sealed class LoxModule(NativeType type)
{
    public NativeType Type { get; } = type;

    public LoxObject Get(Token name) => Type.Get(LoxObject.Nil, name);

    public override string ToString() => $"<module {Type.Name}>";
}
