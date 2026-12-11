using Smolt.Ast;

namespace Smolt.Runtime;

/// <summary>What a paused script does next.</summary>
public enum DebugAction
{
    /// <summary>Run until the next breakpoint.</summary>
    Continue,

    /// <summary>Pause at the next line, inside any function it calls.</summary>
    StepInto,

    /// <summary>Pause at the next line of this function, running any calls on the way.</summary>
    StepOver,

    /// <summary>Pause once this function has returned.</summary>
    StepOut,

    /// <summary>End the run.</summary>
    Stop
}

/// <summary>A function call in progress, as the debugger's call stack shows it.</summary>
/// <param name="Locals">The variables in scope where the function is, innermost first.</param>
/// <param name="IsFile">True for the code at the top level of a file (the script, or a file it imports) rather than a function.</param>
public sealed record StackFrameInfo(string Name, string? File, int Line, IReadOnlyList<VariableNode> Locals, bool IsFile = false);

/// <summary>Where and why a script paused, with its call stack (innermost first) and globals.</summary>
public sealed record PauseInfo(string? File, int Line, string Reason, IReadOnlyList<StackFrameInfo> Frames,
    IReadOnlyList<VariableNode> Globals);

/// <summary>
/// Pauses a running script at breakpoints and steps. The interpreter calls <see cref="Before"/>
/// ahead of each statement; when it pauses, <c>onPause</c> runs on the script's thread and
/// blocks it until it says what to do next. Breakpoints and pause requests can be changed from
/// any thread while the script runs.
/// </summary>
/// <param name="onPause">Shows the pause and waits for the next action.</param>
public sealed class Debugger(Func<PauseInfo, DebugAction> onPause)
{
    private readonly object gate = new();
    private HashSet<(string? File, int Line)> breakpoints = [];
    private volatile bool pauseRequested;

    private DebugAction mode = DebugAction.Continue;
    private int stepDepth;

    /// <summary>
    /// Sets the breakpoints of one file: null for the script being run, otherwise an imported
    /// file's full path. Replaces that file's earlier breakpoints.
    /// </summary>
    public void SetBreakpoints(string? file, IEnumerable<int> lines)
    {
        lock (gate)
        {
            HashSet<(string?, int)> updated = breakpoints.Where(b => !PathEquals(b.File, file)).ToHashSet();
            foreach (int line in lines)
                updated.Add((file, line));

            breakpoints = updated;
        }
    }

    /// <summary>Pauses the script at the next statement it runs.</summary>
    public void RequestPause() => pauseRequested = true;

    /// <summary>Called before each statement, with the statement that contains it, if any.</summary>
    internal void Before(Interpreter interpreter, Stmt stmt, Stmt? parent)
    {
        // A statement inside another that starts on the same line, such as the body of
        // "if (x) print x;", belongs to that line's pause, so it doesn't pause again.
        bool sameLine = parent != null && parent.Line == stmt.Line && PathEquals(parent.File, stmt.File);
        int depth = interpreter.FrameDepth;

        string? reason = null;
        if (pauseRequested)
            reason = "Paused";
        else if (!sameLine && mode switch
                 {
                     DebugAction.StepInto => true,
                     DebugAction.StepOver => depth <= stepDepth,
                     DebugAction.StepOut => depth < stepDepth,
                     _ => false
                 })
            reason = "Step";
        else if (!sameLine && IsBreakpoint(stmt))
            reason = "Breakpoint";

        if (reason == null)
            return;

        pauseRequested = false;
        DebugAction action = onPause(interpreter.Snapshot(stmt, reason));
        if (action == DebugAction.Stop)
            throw new RuntimeError("Execution cancelled.");

        mode = action;
        stepDepth = depth;
    }

    private bool IsBreakpoint(Stmt stmt)
    {
        HashSet<(string? File, int Line)> current = breakpoints;
        return current.Count > 0 && current.Any(b => b.Line == stmt.Line && PathEquals(b.File, stmt.File));
    }

    private static bool PathEquals(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
