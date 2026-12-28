using System.Runtime.CompilerServices;
using Smolt.Parser;

namespace Smolt.Runtime;

public class SmoltInstance(SmoltClass @class)
{
    private readonly Dictionary<string, SmoltObject> fields = new();

    public SmoltClass Class => @class;

    /// <summary>True once a data class's instance is made: its fields can't be set after that.</summary>
    public bool IsFrozen { get; private set; }

    internal void Freeze() => IsFrozen = true;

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

        if (@class.IsData && name.Lexeme == "with")
            return new SmoltObject(new DataWith(this));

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

    /// <summary>A field's value, or nil when it isn't set.</summary>
    internal SmoltObject Field(string name) => fields.GetValueOrDefault(name);

    internal void SetField(string name, SmoltObject value) => fields[name] = value;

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
        : @class.IsData ? DataText
        : ErrorClass.IsError(this) ? ErrorClass.TextOf(this)
        : PlainText;

    /// <summary>
    /// A data class's instance as 'Line(product: "tea", qty: 2)', and inside itself as
    /// 'Line(...)'.
    /// </summary>
    private string DataText =>
        Nesting.Print(this, $"{@class.Name}(...)", () =>
            $"{@class.Name}("
            + string.Join(
                ", ",
                @class.DataFields!.Select(f => $"{f}: {fields.GetValueOrDefault(f).Repr()}")
            )
            + ")"
        );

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

        if (@class.IsData)
        {
            if (ReferenceEquals(this, other))
                return true;

            using Nesting level = Nesting.Enter("compare");
            return other.Class == @class
                && @class.DataFields!.All(f =>
                    fields.GetValueOrDefault(f) == other.fields.GetValueOrDefault(f)
                );
        }

        return ReferenceEquals(this, other);
    }

    /// <summary>
    /// &lt;, &gt;, sorting, min and max: the sign of the class's compare(other), when it has one and a
    /// script runs on this thread; null otherwise. compare must return a number: negative when
    /// this comes first, 0 when neither does, positive when other does.
    /// </summary>
    internal int? CompareTo(SmoltObject other)
    {
        if (
            @class.FindMethod("compare") is not { IsGetter: false, MinArity: <= 1 } method
            || method.Arity is not (1 or ISmoltCallable.Variadic)
            || Interpreter.Running is not { } interpreter
        )
            return null;

        SmoltObject order = interpreter.CallMethod(this, method, [other]);
        return order.IsNumber && !double.IsNaN(order.GetNumber())
            ? SmoltObject.Order(order, Zero)
            : throw new RuntimeError(
                $"{@class.Name}.compare(other) must return a number, not {order.Described}."
            )
            {
                Kind = ErrorKinds.Type,
            };
    }

    private static readonly SmoltObject Zero = new(0);

    /// <summary>
    /// The hash for sets and maps: the class's hash(), which must agree with its equals(), or the
    /// instance's identity for a class without equals. A class with equals but no hash can't be
    /// hashed, as equal instances would land in different places.
    /// </summary>
    internal int HashCode(int depth)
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

        if (@class.IsData && @class.FindMethod("equals") == null)
        {
            HashCode hashed = new();
            hashed.Add(@class);
            // Deep enough (see SmoltObject.Hash): the class, which equal instances share.
            if (depth >= SmoltObject.HashDepth)
                return hashed.ToHashCode();

            foreach (string field in @class.DataFields!)
                hashed.Add(fields.GetValueOrDefault(field).Hash(depth + 1));
            return hashed.ToHashCode();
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

/// <summary>
/// A data class instance's with(changes): a copy made by calling the class with each field's
/// value, or the one the map gives, so init's hint checks run on the new values.
/// </summary>
internal sealed class DataWith(SmoltInstance instance) : ISmoltCallable
{
    public int Arity => 1;

    public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments)
    {
        SmoltClass @class = instance.Class;
        SmoltMap changes = arguments[0].AsMap()
            ?? throw new RuntimeError(
                $"with() takes a map of the fields to change, as .with({{ {@class.DataFields!.FirstOrDefault() ?? "name"}: value }}), not {arguments[0].Described}."
            )
            {
                Kind = ErrorKinds.Type,
            };

        foreach (SmoltObject key in changes.Keys)
        {
            if (!key.IsStr || !@class.DataFields!.Contains(key.AsString()!))
                throw new RuntimeError(
                    $"{@class.Name} has no field {key.Repr()}; its fields are {string.Join(", ", @class.DataFields!)}."
                )
                {
                    Kind = ErrorKinds.Member,
                };
        }

        Dictionary<string, SmoltObject> current = instance.Fields.ToDictionary();
        SmoltObject[] values =
        [
            .. @class.DataFields!.Select(f =>
                changes.Has(new SmoltObject(f))
                    ? changes.Get(new SmoltObject(f))
                    : current.GetValueOrDefault(f)
            ),
        ];
        return @class.Call(interpreter, values);
    }

    public override string ToString() => "<native fn with>";
}
