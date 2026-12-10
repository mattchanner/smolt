namespace Smolt.Runtime;

public class SmoltClass : ISmoltCallable
{
    private readonly SmoltClass? superclass;
    private readonly Dictionary<string, SmoltFunction> methods;
    private readonly Dictionary<string, SmoltFunction> statics;
    private readonly SmoltFunction? initializer;

    public SmoltClass(string name, SmoltClass? superclass, Dictionary<string, SmoltFunction> methods,
        Dictionary<string, SmoltFunction>? statics = null)
    {
        Name = name;
        this.superclass = superclass;
        this.methods = methods;
        this.statics = statics ?? new Dictionary<string, SmoltFunction>();
        initializer = FindMethod("init");
    }

    public string Name { get; }

    public SmoltClass? Superclass => superclass;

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

    public int Arity => initializer?.Arity ?? 0;

    public int MinArity => initializer?.MinArity ?? 0;

    /// <summary>True for this class and the classes that inherit from it.</summary>
    public bool IsOrInherits(SmoltClass other) => this == other || superclass != null && superclass.IsOrInherits(other);

    public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments)
    {
        SmoltInstance instance = new(this);
        initializer?.Bind(instance).Call(interpreter, arguments);
        return new SmoltObject(instance);
    }

    public override string ToString() => Name;
}
