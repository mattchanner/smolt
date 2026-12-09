using static System.DateTime;

namespace Lox.Runtime;

internal class Clock : ILoxCallable
{
    public int Arity => 0;

    public LoxObject Call(Interpreter interpreter, LoxObject[] arguments) =>
        new((UtcNow - UnixEpoch).TotalSeconds);

    public override string ToString() => "<native fn>";
}
