namespace Smolt.Runtime;

public class SmoltClass : ISmoltCallable
{
    private readonly SmoltClass? superclass;
    private readonly Dictionary<string, SmoltFunction> methods;
    private readonly SmoltFunction? initializer;

    public SmoltClass(string name, SmoltClass? superclass, Dictionary<string, SmoltFunction> methods)
    {
        Name = name;
        this.superclass = superclass;
        this.methods = methods;
        initializer = FindMethod("init");
    }

    public string Name { get; }

    public SmoltFunction? FindMethod(string methodName) =>
        methods.GetValueOrDefault(methodName) ?? superclass?.FindMethod(methodName);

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
