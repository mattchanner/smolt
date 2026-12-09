using Smolt.Parser;

namespace Smolt.Runtime;

/// <summary>A built-in namespace of functions, such as Random or File.</summary>
public sealed class SmoltModule(NativeType type)
{
    public NativeType Type { get; } = type;

    public SmoltObject Get(Token name) => Type.Get(SmoltObject.Nil, name);

    public override string ToString() => $"<module {Type.Name}>";
}
