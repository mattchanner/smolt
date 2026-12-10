using Smolt.Ast;

namespace Smolt.Runtime;

public class SmoltFunction(FunctionStmt function, Environment? closure, bool isInitializer) : ISmoltCallable
{
    public int Arity => function.Parameters.Count;

    public int MinArity => function.Defaults.TakeWhile(d => d == null).Count();

    /// <summary>Returns a copy of the method with 'self' bound, in its own one-slot scope.</summary>
    public SmoltFunction Bind(SmoltInstance instance)
    {
        Environment environment = new(closure, 1);
        environment.Values[0] = new SmoltObject(instance);
        return new SmoltFunction(function, environment, isInitializer);
    }

    public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments)
    {
        Environment env = new(closure, function.SlotCount);
        Array.Copy(arguments, env.Values, arguments.Length);
        if (arguments.Length < function.Parameters.Count)
            interpreter.ApplyDefaults(function.Defaults, arguments.Length, env);

        SmoltObject result = interpreter.ExecuteFunctionBody(function.Body, env);

        // An initializer always returns the instance, even after a bare 'return;'.
        return isInitializer ? closure!.Values[0]! : result;
    }

    public override string ToString() => $"<fn {function.Name.Lexeme}>";
}
