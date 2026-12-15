using System.Runtime.CompilerServices;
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
            throw new RuntimeError(name, Interpreter.NoGetter(name)) { Kind = ErrorKinds.Member };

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

    /// <summary>
    /// ==: the class's equals(other), when it has one and a script runs on this thread (its
    /// result's truth); otherwise whether they are the same instance.
    /// </summary>
    internal bool IsEqualTo(SmoltInstance other)
    {
        if (
            @class.FindMethod("equals") is { IsGetter: false, MinArity: <= 1 } method
            && method.Arity is 1 or ISmoltCallable.Variadic
            && Interpreter.Running is { } interpreter
        )
            return interpreter.CallMethod(this, method, [new SmoltObject(other)]).IsTruthy();

        return ReferenceEquals(this, other);
    }

    /// <summary>
    /// The hash for sets and maps: the class's hash(), which must agree with its equals(), or the
    /// instance's identity for a class without equals. A class with equals but no hash can't be
    /// hashed, as equal instances would land in different places.
    /// </summary>
    internal int HashCode()
    {
        SmoltFunction? hash = @class.FindMethod("hash");
        if (hash is { IsGetter: false, MinArity: 0 } && Interpreter.Running is { } interpreter)
        {
            SmoltObject value = interpreter.CallMethod(this, hash, []);
            return value.IsNumber
                ? value.GetHashCode()
                : throw new RuntimeError(
                    $"{@class.Name}.hash() must return a number, not {value.Described}."
                );
        }

        if (@class.FindMethod("equals") != null && Interpreter.Running != null)
            throw new RuntimeError(
                $"{@class.Name} has equals() but no hash(), so it can't be a set item or map key."
            );

        return RuntimeHelpers.GetHashCode(this);
    }

    /// <summary>"Account instance": the printed form without running the script's toString().</summary>
    public string PlainText => $"{@class.Name} instance";
}
