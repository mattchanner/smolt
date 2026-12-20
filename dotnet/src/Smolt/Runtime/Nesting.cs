using System.Runtime.CompilerServices;

namespace Smolt.Runtime;

/// <summary>
/// A level of a walk over a nested value. Printing, ==, Json.stringify and conversions to and from
/// .NET recurse once for each list, map, set or data instance they go into, so each level counts
/// towards the running interpreter's <see cref="Interpreter.MaxCallDepth"/> as a call does. A
/// value nested deeper than calls may go (built in a loop, or holding itself) is then a runtime
/// error rather than a stack overflow that ends the process. With no script running on the
/// thread, levels are counted here against the depth a script thread allows (or, in a browser,
/// the in-place one), and on any thread a stack nearly used up stops the walk too.
/// </summary>
internal readonly ref struct Nesting
{
    [ThreadStatic]
    private static int depth;

    [ThreadStatic]
    private static HashSet<object>? printing;

    private readonly Interpreter? interpreter;

    private Nesting(Interpreter? interpreter) => this.interpreter = interpreter;

    /// <summary>Goes a level deeper, or throws saying the value is nested too deeply to <paramref name="doing"/>.</summary>
    public static Nesting Enter(string doing)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw TooDeep(doing);

        if (Interpreter.Running is { } running)
        {
            running.EnterLevel(doing);
            return new Nesting(running);
        }

        int most = OperatingSystem.IsBrowser()
            ? SmoltLang.InPlaceMaxCallDepth
            : Interpreter.DefaultMaxCallDepth;
        if (depth >= most)
            throw TooDeep(doing);

        depth++;
        return new Nesting(null);
    }

    public void Dispose()
    {
        if (interpreter != null)
            interpreter.LeaveLevel();
        else
            depth--;
    }

    internal static RuntimeError TooDeep(string doing) =>
        new($"The value is nested too deeply to {doing}.");

    /// <summary>
    /// A list's, map's, set's or data instance's printed form, made by <paramref name="text"/>; or
    /// <paramref name="repeated"/>, such as "[...]", where it is printed inside itself.
    /// </summary>
    internal static string Print(object container, string repeated, Func<string> text)
    {
        HashSet<object> path = printing ??= new(ReferenceEqualityComparer.Instance);
        if (path.Contains(container))
            return repeated;

        using Nesting level = Enter("print");
        path.Add(container);
        try
        {
            return text();
        }
        finally
        {
            path.Remove(container);
        }
    }
}
