using Smolt.Parser;

namespace Smolt.Runtime;

/// <summary>
/// A namespace of values: a built-in one such as Random or File, or an imported script,
/// whose globals are its members.
/// </summary>
public sealed class SmoltModule
{
    public SmoltModule(NativeType type)
    {
        Name = type.Name;
        Type = type;
    }

    /// <param name="path">The script's full path.</param>
    public SmoltModule(string name, string path, Globals globals)
    {
        Name = name;
        Path = path;
        Globals = globals;
    }

    public string Name { get; }

    /// <summary>For built-in modules: their functions.</summary>
    public NativeType? Type { get; }

    /// <summary>For imported scripts: the file's full path.</summary>
    public string? Path { get; }

    /// <summary>For imported scripts: the script's globals.</summary>
    public Globals? Globals { get; }

    /// <summary>For imported scripts: the globals the script declared, leaving out the built-ins.</summary>
    public IEnumerable<(string Name, SmoltObject Value)> Members =>
        Globals == null
            ? []
            : Globals.Names
                .Select(name => (name, Globals.TryGet(name, out SmoltObject value) ? value : SmoltObject.Nil))
                .Where(m => !Builtins.IsBuiltin(m.name, m.Item2));

    public SmoltObject Get(Token name, Interpreter interpreter)
    {
        if (Type != null)
            return Type.Get(SmoltObject.Nil, name, interpreter);

        if (Globals!.TryGet(name.Lexeme, out SmoltObject value) && !Builtins.IsBuiltin(name.Lexeme, value))
            return value;

        throw new RuntimeError(name, $"The module '{Name}' has no '{name.Lexeme}'.");
    }

    public override string ToString() => $"<module {Name}>";
}
