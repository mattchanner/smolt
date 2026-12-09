using Lox.Ast;

namespace Lox.Runtime;

public class LoxFunction(FunctionStmt function, Environment? closure, bool isInitializer) : ILoxCallable
{
    public int Arity => function.Parameters.Count;

    /// <summary>Returns a copy of the method with 'self' bound, in its own one-slot scope.</summary>
    public LoxFunction Bind(LoxInstance instance)
    {
        Environment environment = new(closure, 1);
        environment.Values[0] = new LoxObject(instance);
        return new LoxFunction(function, environment, isInitializer);
    }

    public LoxObject Call(Interpreter interpreter, LoxObject[] arguments)
    {
        Environment env = new(closure, function.SlotCount);
        Array.Copy(arguments, env.Values, arguments.Length);

        LoxObject result = interpreter.ExecuteFunctionBody(function.Body, env);

        // An initializer always returns the instance, even after a bare 'return;'.
        return isInitializer ? closure!.Values[0]! : result;
    }

    public override string ToString() => $"<fn {function.Name.Lexeme}>";
}
