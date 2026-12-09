namespace Lox.Runtime;

public interface ILoxCallable
{
    /// <summary>Arity value meaning "any number of arguments; Call checks them".</summary>
    const int Variadic = -1;

    int Arity { get; }

    /// <summary>
    /// Calls the function. Errors may be thrown as <see cref="RuntimeError"/> without a
    /// token; the interpreter attributes them to the call site.
    /// </summary>
    LoxObject Call(Interpreter interpreter, LoxObject[] arguments);
}
