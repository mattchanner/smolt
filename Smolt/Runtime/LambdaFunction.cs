using Smolt.Ast;

namespace Smolt.Runtime;

internal class LambdaFunction(LambdaExpression expression, Environment? closure, Globals globals) : ISmoltCallable
{
    public int Arity => expression.Parameters.Count;

    public int MinArity => expression.Defaults.TakeWhile(d => d == null).Count();

    /// <summary>Its source, for help(): the parameters and documentation.</summary>
    public LambdaExpression Expression => expression;

    public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments)
    {
        Environment env = new(closure, expression.SlotCount, expression.SlotNames);
        Array.Copy(arguments, env.Values, arguments.Length);
        if (arguments.Length < expression.Parameters.Count)
            interpreter.ApplyDefaults(expression.Defaults, arguments.Length, env);

        return interpreter.ExecuteFunctionBody(expression.Body, env, globals, "<lambda>", expression.Keyword.Line);
    }

    public override string ToString() => "<lambda>";
}
