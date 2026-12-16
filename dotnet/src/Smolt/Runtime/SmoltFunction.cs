using Smolt.Ast;

namespace Smolt.Runtime;

public class SmoltFunction : IScriptCallable
{
    private readonly FunctionStmt function;
    private readonly Environment? closure;
    private readonly bool isInitializer;
    private readonly GlobalBinding? globals;

    /// <param name="globals">The globals of the file the function was declared in, which its body reads.</param>
    internal SmoltFunction(
        FunctionStmt function,
        Environment? closure,
        bool isInitializer,
        GlobalBinding? globals = null
    )
    {
        this.function = function;
        this.closure = closure;
        this.isInitializer = isInitializer;
        this.globals = globals;
    }

    /// <summary>The scope it was declared in; null at the top level of a file.</summary>
    internal Environment? Closure => closure;

    /// <summary>The globals of the file it was declared in.</summary>
    internal GlobalBinding? Globals => globals;

    // With a "..." parameter any number above the minimum fits, and Call checks the minimum.
    public int Arity => function.HasRest ? ISmoltCallable.Variadic : function.Parameters.Count;

    public int MinArity => function.RequiredCount;

    /// <summary>A getter, 'name { ... }', which runs when its property is read.</summary>
    public bool IsGetter => function.IsGetter;

    /// <summary>A setter, 'set name(value) { ... }', which runs when its property is assigned.</summary>
    public bool IsSetter => function.IsSetter;

    /// <summary>Its declaration, for help(): the name, parameters and documentation.</summary>
    public FunctionStmt Declaration => function;

    /// <summary>Returns a copy of the method with 'self' bound, in its own one-slot scope.</summary>
    public SmoltFunction Bind(SmoltInstance instance) => Bind(new SmoltObject(instance));

    /// <summary>
    /// Returns a copy with 'self' bound to any value: an instance for an ordinary method,
    /// the class it was called on for a static one.
    /// </summary>
    public SmoltFunction Bind(SmoltObject self)
    {
        Environment environment = new(closure, 1, Environment.SelfNames);
        environment.Values[0] = self;
        return new SmoltFunction(function, environment, isInitializer, globals);
    }

    public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments)
    {
        Environment env = Scope();
        Parameters.Bind(
            interpreter,
            arguments,
            function.Parameters.Count,
            function.Defaults,
            function.HasRest,
            env,
            globals
        );
        return Run(interpreter, env);
    }

    private Environment Scope() =>
        Environment.Scope(closure, function.SlotCount, function.SlotNames);

    Environment? IScriptCallable.NewScope() => function.HasRest ? null : Scope();

    /// <summary>
    /// For a method: a scope for calling it on <paramref name="self"/>, inside a one-slot 'self'
    /// scope as <see cref="Bind(SmoltObject)"/> makes, but without a bound copy. Null with a "..." parameter.
    /// </summary>
    internal Environment? ScopeFor(SmoltObject self)
    {
        if (function.HasRest)
            return null;

        Environment selfScope = new(closure, 1, Environment.SelfNames);
        selfScope.Values[0] = self;
        return Environment.Scope(selfScope, function.SlotCount, function.SlotNames);
    }

    IFunctionNode? IScriptCallable.Declaration => function;

    SmoltObject IScriptCallable.Run(
        Interpreter interpreter,
        Environment env,
        int given,
        bool[]? named
    )
    {
        if (given < function.Parameters.Count)
            interpreter.ApplyDefaults(function.Defaults, given, env, globals, named);
        return Run(interpreter, env);
    }

    /// <summary>
    /// Runs the body in a scope whose parameters are bound. The scope's enclosing one stands for
    /// the closure, which is the same unless the scope came from <see cref="ScopeFor"/>.
    /// </summary>
    private SmoltObject Run(Interpreter interpreter, Environment env)
    {
        Environment? closure = env.Enclosing;
        if (function.HintedParameters.Length > 0 && interpreter.CheckHints)
            HintChecks.Check(
                interpreter,
                function,
                // An init is called through its class, which the error names: "Line(qty: number)".
                isInitializer && closure?.Values[0].AsSmoltInstance() is { } made
                    ? made.Class.Name
                    : function.Name.Lexeme,
                env,
                closure,
                globals
            );

        if (function.IsGenerator)
            return interpreter.NewGenerator(function.Body, env, globals, Name, function.Name.Line);

        SmoltObject result = interpreter.ExecuteFunctionBody(
            function.Body,
            env,
            globals,
            Name,
            function.Name.Line
        );

        // An initializer always returns the instance, even after a bare 'return;'.
        return isInitializer ? closure!.Values[0]! : result;
    }

    /// <summary>The name the debugger's call stack shows.</summary>
    private string Name =>
        function.IsGetter ? $"{function.Name.Lexeme} (getter)"
        : function.IsSetter ? $"{function.Name.Lexeme} (setter)"
        : function.Name.Lexeme;

    public override string ToString() => $"<fn {function.Name.Lexeme}>";
}
