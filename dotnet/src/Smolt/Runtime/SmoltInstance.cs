using Smolt.Parser;

namespace Smolt.Runtime;

public class SmoltInstance(SmoltClass @class)
{
    private readonly Dictionary<string, SmoltObject> fields = new();

    public SmoltClass Class => @class;

    /// <summary>The instance's fields, in the order they were first set.</summary>
    public IEnumerable<KeyValuePair<string, SmoltObject>> Fields => fields;

    /// <summary>A field, a method bound to this instance, or a getter's value.</summary>
    public SmoltObject Get(Token name, Interpreter interpreter)
    {
        if (fields.TryGetValue(name.Lexeme, out SmoltObject? value))
            return value;

        SmoltFunction? method = @class.FindMethod(name.Lexeme);
        if (method != null)
            return interpreter.Member(method.Bind(this), name);

        if (@class.HasAccessors && @class.FindSetter(name.Lexeme) != null)
            throw new RuntimeError(name, Interpreter.NoGetter(name));

        if (@class.FindStatic(name.Lexeme) != null)
            throw new RuntimeError(name, $"'{name.Lexeme}' is a static method; call it on the class, as {@class.Name}.{name.Lexeme}.");

        throw new RuntimeError(name, $"Undefined property '{name.Lexeme}'.");
    }

    public void Set(Token name, SmoltObject value) => fields[name.Lexeme] = value;

    public override string ToString() => $"{@class.Name} instance";
}
