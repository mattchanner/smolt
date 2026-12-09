namespace Lox.Runtime;

public class LoxClass : ILoxCallable
{
    private readonly LoxClass? superclass;
    private readonly Dictionary<string, LoxFunction> methods;
    private readonly LoxFunction? initializer;

    public LoxClass(string name, LoxClass? superclass, Dictionary<string, LoxFunction> methods)
    {
        Name = name;
        this.superclass = superclass;
        this.methods = methods;
        initializer = FindMethod("init");
    }

    public string Name { get; }

    public LoxFunction? FindMethod(string methodName) =>
        methods.GetValueOrDefault(methodName) ?? superclass?.FindMethod(methodName);

    public int Arity => initializer?.Arity ?? 0;

    public LoxObject Call(Interpreter interpreter, LoxObject[] arguments)
    {
        LoxInstance instance = new(this);
        initializer?.Bind(instance).Call(interpreter, arguments);
        return new LoxObject(instance);
    }

    public override string ToString() => Name;
}
