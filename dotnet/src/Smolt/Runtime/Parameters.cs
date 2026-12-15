using Smolt.Ast;

namespace Smolt.Runtime;

/// <summary>Puts a call's arguments into the parameters of a Smolt function or lambda.</summary>
internal static class Parameters
{
    /// <summary>How many arguments must be given: those before the first default, not counting a "..." one.</summary>
    public static int FixedCount(int count, List<ParameterDefault?> defaults, bool hasRest) =>
        defaults.Take(hasRest ? count - 1 : count).TakeWhile(d => d == null).Count();

    /// <summary>
    /// Copies the arguments into the first slots, fills in defaults for those left out, and with a
    /// "..." parameter gives it the arguments past the others as a list. Defaults read
    /// <paramref name="globals"/>, those of the file the function came from.
    /// </summary>
    public static void Bind(
        Interpreter interpreter,
        SmoltObject[] arguments,
        int count,
        List<ParameterDefault?> defaults,
        bool hasRest,
        Environment env,
        GlobalBinding? globals
    )
    {
        if (!hasRest)
        {
            Array.Copy(arguments, env.Values, arguments.Length);
            if (arguments.Length < count)
                interpreter.ApplyDefaults(defaults, arguments.Length, env, globals);
            return;
        }

        int fixedCount = count - 1;
        int required = FixedCount(count, defaults, hasRest);
        if (arguments.Length < required)
        {
            string expected = required == 1 ? "1 argument" : $"{required} arguments";
            throw new RuntimeError($"Expected at least {expected} but got {arguments.Length}.")
            {
                Kind = ErrorKinds.Arguments,
            };
        }

        int given = Math.Min(arguments.Length, fixedCount);
        Array.Copy(arguments, env.Values, given);
        env.Values[fixedCount] = new SmoltObject(new SmoltList(arguments.Skip(fixedCount)));
        if (given < fixedCount)
            interpreter.ApplyDefaults(defaults, given, env, globals);
    }
}
