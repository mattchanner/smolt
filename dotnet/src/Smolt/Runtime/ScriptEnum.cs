using Smolt.Parser;

namespace Smolt.Runtime;

/// <summary>
/// An enum a script declared: 'enum Status { Pending, Shipped }'. To scripts it is a class whose
/// members are values (Status.Shipped), with values() and parse(name) as a .NET enum has. Its
/// members are made once, when the declaration runs, so == between them is identity.
/// </summary>
public sealed class ScriptEnum : ISmoltCallable
{
    private readonly Dictionary<string, SmoltObject> byName = new();

    public ScriptEnum(string name, IEnumerable<(string Name, long Value)> members)
    {
        Name = name;
        List<SmoltObject> values = [];
        foreach ((string memberName, long value) in members)
        {
            SmoltObject member = new(new ScriptEnumMember(this, memberName, value));
            byName[memberName] = member;
            values.Add(member);
        }

        Members = values;
    }

    public string Name { get; }

    /// <summary>The members, as values, in the order they were declared.</summary>
    public IReadOnlyList<SmoltObject> Members { get; }

    /// <summary>The '//' comment lines above the declaration, which help() shows.</summary>
    public string? Documentation { get; init; }

    /// <summary>The member with exactly that name, or null.</summary>
    public SmoltObject? Find(string name) =>
        byName.TryGetValue(name, out SmoltObject member) ? member : null;

    /// <summary>The member with that name ignoring case, as parse(name) finds it, or null.</summary>
    public SmoltObject? Parse(string name)
    {
        if (Find(name) is { } exact)
            return exact;

        foreach (SmoltObject member in Members)
        {
            if (
                string.Equals(
                    member.AsScriptEnumMember()!.Name,
                    name,
                    StringComparison.OrdinalIgnoreCase
                )
            )
                return member;
        }

        return null;
    }

    /// <summary>'Status.name': a member, or values and parse.</summary>
    public SmoltObject Get(SmoltObject self, Token name) =>
        Find(name.Lexeme)
        ?? (
            Library.ScriptEnumType.Find(name.Lexeme) != null
                ? Library.ScriptEnumType.Get(self, name)
                : throw new RuntimeError(name, $"{Name} has no member '{name.Lexeme}'.")
                {
                    Kind = ErrorKinds.Member,
                }
        );

    /// <summary>Whether a value is one of this enum's members.</summary>
    public bool Has(SmoltObject value) => value.AsScriptEnumMember()?.Enum == this;

    public int Arity => ISmoltCallable.Variadic;

    public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments) =>
        throw new RuntimeError(
            Members.Count > 0
                ? $"{Name} is an enum: use one of its members, as {Name}.{Members[0].AsScriptEnumMember()!.Name}."
                : $"{Name} is an enum, and can't be called."
        );

    public override string ToString() => $"<enum {Name}>";
}

/// <summary>A member of a <see cref="ScriptEnum"/>: it prints as its name, and has a whole-number value.</summary>
public sealed class ScriptEnumMember(ScriptEnum @enum, string name, long value)
{
    public ScriptEnum Enum { get; } = @enum;
    public string Name { get; } = name;
    public long Value { get; } = value;

    public override string ToString() => Name;
}
