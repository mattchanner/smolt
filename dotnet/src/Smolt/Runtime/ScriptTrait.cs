using Smolt.Ast;

namespace Smolt.Runtime;

/// <summary>
/// A trait a script declared: "trait Comparable { compare(other); lessThan(other) { ... } }".
/// A class takes it with "class Money with Comparable": its default methods are copied into the
/// class (unless the class has its own), and the class must have each required method. To
/// scripts it is a class-like value that 'is', hints and match patterns accept.
/// </summary>
public sealed class ScriptTrait(
    string name,
    IReadOnlyDictionary<string, SmoltFunction> defaults,
    IReadOnlyList<FunctionStmt> required
) : ISmoltCallable
{
    public string Name { get; } = name;

    /// <summary>The methods and getters with bodies, by name, which a class taking the trait gets.</summary>
    public IReadOnlyDictionary<string, SmoltFunction> Defaults { get; } = defaults;

    /// <summary>The methods without bodies, which a class taking the trait must have.</summary>
    public IReadOnlyList<FunctionStmt> Required { get; } = required;

    /// <summary>The '//' comment lines above the declaration, which help() shows.</summary>
    public string? Documentation { get; init; }

    public int Arity => ISmoltCallable.Variadic;

    public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments) =>
        throw new RuntimeError(
            $"{Name} is a trait, so it can't be made: a class takes it, as class Money with {Name}."
        )
        {
            Kind = ErrorKinds.Type,
        };

    public override string ToString() => $"<trait {Name}>";
}
