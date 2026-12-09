using Lox.Ast;

namespace Lox.Runtime;

internal class LambdaFunction(LambdaExpression expression, Environment? closure) : ILoxCallable
{
    public int Arity => expression.Parameters.Count;

    public LoxObject Call(Interpreter interpreter, LoxObject[] arguments)
    {
        Environment env = new(closure, expression.SlotCount);
        Array.Copy(arguments, env.Values, arguments.Length);

        return interpreter.ExecuteFunctionBody(expression.Body, env);
    }

    public override string ToString() => "<lambda>";
}
