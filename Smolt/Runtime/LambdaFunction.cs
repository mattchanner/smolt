using Smolt.Ast;

namespace Smolt.Runtime;

internal class LambdaFunction(LambdaExpression expression, Environment? closure) : ISmoltCallable
{
    public int Arity => expression.Parameters.Count;

    public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments)
    {
        Environment env = new(closure, expression.SlotCount);
        Array.Copy(arguments, env.Values, arguments.Length);

        return interpreter.ExecuteFunctionBody(expression.Body, env);
    }

    public override string ToString() => "<lambda>";
}
