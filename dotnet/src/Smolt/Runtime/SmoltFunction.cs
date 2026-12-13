using Smolt.Ast;

namespace Smolt.Runtime;

public class SmoltFunction : ISmoltCallable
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

    public int MinArity =>
        Parameters.FixedCount(function.Parameters.Count, function.Defaults, function.HasRest);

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
        Environment env = new(closure, function.SlotCount, function.SlotNames);
        Parameters.Bind(
            interpreter,
            arguments,
            function.Parameters.Count,
            function.Defaults,
            function.HasRest,
            env,
            globals
        );
        if (function.HintedParameters.Length > 0 && interpreter.CheckHints)
            HintChecks.Check(interpreter, function, function.Name.Lexeme, env, closure, globals);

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
