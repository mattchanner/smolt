using static System.DateTime;

namespace Smolt.Runtime;

internal class Clock : ISmoltCallable
{
    public int Arity => 0;

    public SmoltObject Call(Interpreter interpreter, SmoltObject[] arguments) =>
        new((interpreter.Time.GetUtcNow().UtcDateTime - UnixEpoch).TotalSeconds);

    public override string ToString() => "<native fn>";
}
