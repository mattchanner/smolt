using Smolt.Modules;
using Smolt.Runtime;

namespace Smolt.Tests;

public record MonsterDefinition(
    string Glyph,
    int Hp,
    string Colour = "white",
    Func<Mob, Arena, object?>? Act = null
)
{
    [Doc("How fast.")]
    public int Speed { get; init; } = 1;
}

public class Mob
{
    public int Hp { get; set; }
}

public class Arena
{
    public void Hit() { }
}

public record Node(string Name, Node? Next = null);

public delegate bool ItemUse(Mob user, Arena arena);

public class Registry
{
    public void Monster(string id, MonsterDefinition definition) { }

    public void On(string evt, ScriptValue handler) { }
}

public record Holder(MonsterDefinition Definition);

public class TwoAdds
{
    public void Add(MonsterDefinition d) { }

    public void Add(Node n) { }
}

public class Person
{
    public Person(string name) => Name = name;

    public Person(string first, string last) => Name = first + " " + last;

    public string Name { get; }
}
