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
