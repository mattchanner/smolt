using Smolt.Ast;

namespace Smolt.Runtime;

internal class LambdaFunction(
    LambdaExpression expression,
    Environment? closure,
    GlobalBinding globals
) : IScriptCallable
{
    /// <summary>The scope it was made in; null at the top level of a file.</summary>
    internal Environment? Closure => closure;

    /// <summary>The globals of the file it was made in.</summary>
    internal GlobalBinding Globals => globals;

    public int Arity => expression.HasRest ? ISmoltCallable.Variadic : expression.Parameters.Count;

    public int MinArity => expression.RequiredCount;

    /// <summary>Its source, for help(): the parameters and documentation.</summary>
    public LambdaExpression Expression => expression;

    public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments)
    {
        Environment env = Scope();
        Parameters.Bind(
            interpreter,
            arguments,
            expression.Parameters.Count,
            expression.Defaults,
            expression.HasRest,
            env,
            globals
        );
        return Run(interpreter, env);
    }

    private Environment Scope() =>
        Environment.Scope(closure, expression.SlotCount, expression.SlotNames);

    Environment? IScriptCallable.NewScope() => expression.HasRest ? null : Scope();

    IFunctionNode? IScriptCallable.Declaration => expression;

    SmoltObject IScriptCallable.Run(
        Interpreter interpreter,
        Environment env,
        int given,
        bool[]? named
    )
    {
        if (given < expression.Parameters.Count)
            interpreter.ApplyDefaults(expression.Defaults, given, env, globals, named);
        return Run(interpreter, env);
    }

    /// <summary>Runs the body in a scope whose parameters are bound.</summary>
    private SmoltObject Run(Interpreter interpreter, Environment env)
    {
        if (expression.HintedParameters.Length > 0 && interpreter.CheckHints)
            HintChecks.Check(interpreter, expression, "lambda", env, closure, globals);

        if (expression.IsGenerator)
            return interpreter.NewGenerator(
                expression.Body,
                env,
                globals,
                "<lambda>",
                expression.Keyword.Line
            );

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
