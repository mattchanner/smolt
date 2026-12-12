using Smolt.Ast;

namespace Smolt.Runtime;

internal class LambdaFunction(LambdaExpression expression, Environment? closure, GlobalBinding globals) : ISmoltCallable
{
    public int Arity => expression.HasRest ? ISmoltCallable.Variadic : expression.Parameters.Count;

    public int MinArity => Parameters.FixedCount(expression.Parameters.Count, expression.Defaults, expression.HasRest);

    /// <summary>Its source, for help(): the parameters and documentation.</summary>
    public LambdaExpression Expression => expression;

    public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments)
    {
        Environment env = new(closure, expression.SlotCount, expression.SlotNames);
        Parameters.Bind(interpreter, arguments, expression.Parameters.Count, expression.Defaults, expression.HasRest, env, globals);

        return interpreter.ExecuteFunctionBody(expression.Body, env, globals, "<lambda>", expression.Keyword.Line);
    }

    public override string ToString() => "<lambda>";
}
