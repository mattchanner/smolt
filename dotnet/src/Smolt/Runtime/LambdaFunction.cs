using Smolt.Ast;

namespace Smolt.Runtime;

internal class LambdaFunction(
    LambdaExpression expression,
    Environment? closure,
    GlobalBinding globals
) : ISmoltCallable
{
    /// <summary>The scope it was made in; null at the top level of a file.</summary>
    internal Environment? Closure => closure;

    /// <summary>The globals of the file it was made in.</summary>
    internal GlobalBinding Globals => globals;

    public int Arity => expression.HasRest ? ISmoltCallable.Variadic : expression.Parameters.Count;

    public int MinArity =>
        Parameters.FixedCount(expression.Parameters.Count, expression.Defaults, expression.HasRest);

    /// <summary>Its source, for help(): the parameters and documentation.</summary>
    public LambdaExpression Expression => expression;

    public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments)
    {
        Environment env = new(closure, expression.SlotCount, expression.SlotNames);
        Parameters.Bind(
            interpreter,
            arguments,
            expression.Parameters.Count,
            expression.Defaults,
            expression.HasRest,
            env,
            globals
        );
        if (expression.HintedParameters.Length > 0 && interpreter.CheckHints)
            HintChecks.Check(interpreter, expression, "lambda", env, closure, globals);

        return interpreter.ExecuteFunctionBody(
            expression.Body,
            env,
            globals,
            "<lambda>",
            expression.Keyword.Line
        );
    }

    public override string ToString() => "<lambda>";
}
