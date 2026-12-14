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
        if (fields.TryGetValue(name.Lexeme, out SmoltObject value))
            return value;

        SmoltFunction? method = @class.FindMethod(name.Lexeme);
        if (method != null)
            return interpreter.Member(method.Bind(this), name);

        if (@class.HasAccessors && @class.FindSetter(name.Lexeme) != null)
            throw new RuntimeError(name, Interpreter.NoGetter(name));

        if (@class.FindStatic(name.Lexeme) != null)
            throw new RuntimeError(
                name,
                $"'{name.Lexeme}' is a static method; call it on the class, as {@class.Name}.{name.Lexeme}."
            );

        throw new RuntimeError(name, $"Undefined property '{name.Lexeme}'.");
    }

    /// <summary>
    /// The method <see cref="Get"/> would bind for the name, when it is an ordinary method (not a
    /// getter) that no field hides; otherwise null.
    /// </summary>
    internal SmoltFunction? PlainMethod(string name) =>
        !fields.ContainsKey(name) && @class.FindMethod(name) is { IsGetter: false } method
            ? method
            : null;

    public void Set(Token name, SmoltObject value) => fields[name.Lexeme] = value;

    /// <summary>A copy of the fields, for a snapshot.</summary>
    internal KeyValuePair<string, SmoltObject>[] CopyFields() => [.. fields];

    /// <summary>Puts the fields back as a snapshot copied them, unless they are still the same.</summary>
    internal void PutBack(KeyValuePair<string, SmoltObject>[] copied)
    {
        if (fields.Count == copied.Length)
        {
            int i = 0;
            bool same = true;
            foreach (KeyValuePair<string, SmoltObject> field in fields)
            {
                KeyValuePair<string, SmoltObject> was = copied[i++];
                if (field.Key != was.Key || !field.Value.IsSameAs(was.Value))
                {
                    same = false;
                    break;
                }
            }

            if (same)
                return;
        }

        fields.Clear();
        foreach ((string name, SmoltObject value) in copied)
            fields[name] = value;
    }

    /// <summary>
    /// The instance's printed form: what its class's toString() returns while a script runs on
    /// this thread, otherwise <see cref="PlainText"/>.
    /// </summary>
    public override string ToString() =>
        @class.FindMethod("toString") is { IsGetter: false, MinArity: 0 } method
        && Interpreter.Running is { } interpreter
            ? interpreter.TextOf(this, method)
            : PlainText;

    /// <summary>"Account instance": the printed form without running the script's toString().</summary>
    public string PlainText => $"{@class.Name} instance";
}
