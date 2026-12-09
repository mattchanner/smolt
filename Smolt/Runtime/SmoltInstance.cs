using Smolt.Parser;

namespace Smolt.Runtime;

public class SmoltInstance(SmoltClass @class)
{
    private readonly Dictionary<string, SmoltObject> fields = new();

    public SmoltClass Class => @class;

    /// <summary>The instance's fields, in the order they were first set.</summary>
    public IEnumerable<KeyValuePair<string, SmoltObject>> Fields => fields;

    public SmoltObject Get(Token name)
    {
        if (fields.TryGetValue(name.Lexeme, out SmoltObject? value))
            return value;

        SmoltFunction? method = @class.FindMethod(name.Lexeme);
        if (method != null)
            return new SmoltObject(method.Bind(this));

        throw new RuntimeError(name, $"Undefined property '{name.Lexeme}'.");
    }

    public void Set(Token name, SmoltObject value) => fields[name.Lexeme] = value;

    public override string ToString() => $"{@class.Name} instance";
}
