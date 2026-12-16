using Smolt.Ast;

namespace Smolt.Runtime;

public class SmoltClass : IScriptCallable
{
    private readonly SmoltClass? superclass;
    private readonly Dictionary<string, SmoltFunction> methods;
    private readonly Dictionary<string, SmoltFunction> statics;
    private readonly Dictionary<string, SmoltFunction> setters;
    private readonly Dictionary<string, SmoltFunction> staticSetters;
    private readonly SmoltFunction? initializer;
    private readonly SmoltFunction? fieldInitializer;

    public SmoltClass(
        string name,
        SmoltClass? superclass,
        Dictionary<string, SmoltFunction> methods,
        Dictionary<string, SmoltFunction>? statics = null,
        Dictionary<string, SmoltFunction>? setters = null,
        Dictionary<string, SmoltFunction>? staticSetters = null,
        SmoltFunction? fieldInitializer = null
    )
    {
        this.fieldInitializer = fieldInitializer;
        HasFields = fieldInitializer != null || superclass is { HasFields: true };
        Name = name;
        this.superclass = superclass;
        this.methods = methods;
        this.statics = statics ?? new Dictionary<string, SmoltFunction>();
        this.setters = setters ?? new Dictionary<string, SmoltFunction>();
        this.staticSetters = staticSetters ?? new Dictionary<string, SmoltFunction>();
        initializer = FindMethod("init");
        HasAccessors =
            this.setters.Count > 0
            || methods.Values.Any(m => m.IsGetter)
            || superclass is { HasAccessors: true };
    }

    /// <summary>
    /// True when this class or a superclass has an instance getter or setter, so assigning a
    /// field must check for one first. Most classes have none, which keeps their field writes fast.
    /// </summary>
    public bool HasAccessors { get; }

    public string Name { get; }

    /// <summary>True when this class or a superclass declares fields in its body, which each new instance gets before 'init' runs.</summary>
    public bool HasFields { get; }

    /// <summary>Sets the fields declared in the class bodies, the superclass's first, on a new instance.</summary>
    private void InitializeFields(Interpreter interpreter, SmoltInstance instance)
    {
        superclass?.InitializeFields(interpreter, instance);
        fieldInitializer?.Bind(instance).Call(interpreter, []);
    }

    private SmoltInstance New(Interpreter interpreter)
    {
        SmoltInstance instance = new(this);
        if (HasFields)
            InitializeFields(interpreter, instance);
        return instance;
    }

    public SmoltClass? Superclass => superclass;

    /// <summary>
    /// For a data class: its fields, in order, which its init takes; null for any other class.
    /// A data class's instances can't change once made, are equal when their fields are, and
    /// print their fields.
    /// </summary>
    public string[]? DataFields { get; init; }

    public bool IsData => DataFields != null;

    /// <summary>The traits the class takes ("with Comparable"), not counting its superclass's.</summary>
    public IReadOnlyList<ScriptTrait> Traits { get; init; } = [];

    /// <summary>Whether this class, or a class it inherits from, takes the trait.</summary>
    public bool HasTrait(ScriptTrait trait) =>
        Traits.Contains(trait) || superclass != null && superclass.HasTrait(trait);

    /// <summary>The class statement that made it, which private names are checked against; null for one made otherwise.</summary>
    public ClassStmt? Declaration { get; init; }

    /// <summary>The comment lines above the class's declaration, which help() shows.</summary>
    public string? Documentation { get; init; }

    /// <summary>The instance methods and getters this class declares, not those it inherits.</summary>
    public IReadOnlyDictionary<string, SmoltFunction> Methods => methods;

    /// <summary>The static methods and getters this class declares, not those it inherits.</summary>
    public IReadOnlyDictionary<string, SmoltFunction> Statics => statics;

    /// <summary>An instance method or getter, here or in a superclass.</summary>
    public SmoltFunction? FindMethod(string methodName) =>
        methods.GetValueOrDefault(methodName) ?? superclass?.FindMethod(methodName);

    /// <summary>A static method or getter, here or in a superclass.</summary>
    public SmoltFunction? FindStatic(string methodName) =>
        statics.GetValueOrDefault(methodName) ?? superclass?.FindStatic(methodName);

    /// <summary>The instance setters this class declares, not those it inherits.</summary>
    public IReadOnlyDictionary<string, SmoltFunction> Setters => setters;

    /// <summary>The static setters this class declares, not those it inherits.</summary>
    public IReadOnlyDictionary<string, SmoltFunction> StaticSetters => staticSetters;

    /// <summary>An instance setter, here or in a superclass.</summary>
    public SmoltFunction? FindSetter(string name) =>
        setters.GetValueOrDefault(name) ?? superclass?.FindSetter(name);

    /// <summary>A static setter, here or in a superclass.</summary>
    public SmoltFunction? FindStaticSetter(string name) =>
        staticSetters.GetValueOrDefault(name) ?? superclass?.FindStaticSetter(name);

    public int Arity => initializer?.Arity ?? 0;

    public int MinArity => initializer?.MinArity ?? 0;

    /// <summary>True for this class and the classes that inherit from it.</summary>
    public bool IsOrInherits(SmoltClass other) =>
        this == other || superclass != null && superclass.IsOrInherits(other);

    public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments)
    {
        SmoltInstance instance = New(interpreter);
        initializer?.Bind(instance).Call(interpreter, arguments);
        if (IsData)
            instance.Freeze();
        return new SmoltObject(instance);
    }

    // A call from a script makes the instance first and runs init in a scope for it, with no bound
    // copy of init. Fields are set in Run, once the arguments have been evaluated.
    Environment? IScriptCallable.NewScope() =>
        initializer == null
            ? Environment.Scope(null, 0)
            : initializer.ScopeFor(new SmoltObject(new SmoltInstance(this)));

    IFunctionNode? IScriptCallable.Declaration => initializer?.Declaration;

    SmoltObject IScriptCallable.Run(
        Interpreter interpreter,
        Environment env,
        int given,
        bool[]? named
    )
    {
        if (initializer == null)
            return new SmoltObject(New(interpreter));

        SmoltInstance instance = env.Enclosing!.Values[0].AsSmoltInstance()!;
        if (HasFields)
            InitializeFields(interpreter, instance);
        SmoltObject made = ((IScriptCallable)initializer).Run(interpreter, env, given, named);
        if (IsData)
            instance.Freeze();
        return made;
    }

    public override string ToString() => Name;
}
