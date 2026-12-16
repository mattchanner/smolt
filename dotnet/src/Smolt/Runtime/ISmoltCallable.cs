using Smolt.Ast;

namespace Smolt.Runtime;

public interface ISmoltCallable
{
    /// <summary>Arity value meaning "any number of arguments; Call checks them".</summary>
    const int Variadic = -1;

    /// <summary>The most arguments the callable takes, or <see cref="Variadic"/>.</summary>
    int Arity { get; }

    /// <summary>The fewest arguments it takes: fewer than <see cref="Arity"/> when parameters have defaults.</summary>
    int MinArity => Arity;

    /// <summary>
    /// Calls the function. Errors may be thrown as <see cref="RuntimeError"/> without a
    /// token; the interpreter attributes them to the call site.
    /// </summary>
    SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments);
}

/// <summary>
/// A function written in Smolt, which a call can give its arguments by putting them straight into
/// the function's scope, with no array in between.
/// </summary>
internal interface IScriptCallable : ISmoltCallable
{
    /// <summary>A new scope for a call, its parameters not yet bound; null when it has a "..." parameter, which needs the array.</summary>
    Environment? NewScope();

    /// <summary>What its parameters are, for a call naming them; null for a class with no init.</summary>
    IFunctionNode? Declaration { get; }

    /// <summary>
    /// Runs the body in a scope from <see cref="NewScope"/> whose first <paramref name="given"/>
    /// parameters hold the arguments, and those after them that <paramref name="named"/> marks.
    /// </summary>
    SmoltObject Run(Interpreter interpreter, Environment env, int given, bool[]? named = null);
}
