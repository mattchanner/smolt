using System.Runtime.CompilerServices;
using Smolt.Ast;
using Smolt.Modules;
using Smolt.Parser;
using Smolt.StandardLibrary;

namespace Smolt.Runtime;

/// <summary>
/// Tree-walking interpreter. Statements return a <see cref="Completion"/> instead of
/// throwing for break / continue / return; local variables are read from the array
/// slots the <see cref="Resolver"/> assigned; globals are looked up by name once and
/// then cached in the running file's <see cref="GlobalBinding"/>, under the number the
/// Resolver gave the name. Nothing is written to the syntax tree, so a compiled
/// <see cref="SmoltScript"/> can be run by several interpreters at once.
/// </summary>
public sealed partial class Interpreter
    : IExprVisitor<SmoltObject>,
        IStmtVisitor<Interpreter.Completion>,
        IScriptContext
{
    public enum Completion
    {
        Normal,
        Break,
        Continue,
        Return,
    }

    /// <summary>The call depth a script may reach by default, on a script thread's large stack.</summary>
    public const int DefaultMaxCallDepth = 10_000;

    /// <summary>Maximum Smolt call depth before a "Stack overflow." runtime error.</summary>
    public int MaxCallDepth { get; set; } = DefaultMaxCallDepth;

    // The script's own globals, and those of the file whose code is running now: an imported
    // file's functions read its globals, wherever they are called from.
    private readonly Globals rootGlobals = new();
    private Globals globals;

    // The running file's globals with the cells its code has looked up, and those cells, which
    // global references index by the number the Resolver gave them (their Slot).
    private GlobalBinding binding;
    private GlobalCell?[] cells;

    // Imported files by full path, each run once per run of the script, and those being run now.
    private readonly Dictionary<string, SmoltModule> modules = new(
        StringComparer.OrdinalIgnoreCase
    );
    private readonly List<string> importing = [];
    private string? currentDirectory;
    internal Environment? environment;
    internal SmoltObject returnValue = SmoltObject.Nil;
    private int callDepth;

    // How many try blocks with a catch the script is inside, counting calls: an error with none is uncaught.
    private int catching;

    private TextWriter output = TextWriter.Null;
    private CancellationToken cancellation;

    // Debugging: the function calls in progress (only kept while a debugger is attached), and
    // the statement running now, so one nested on the same line doesn't pause again.
    private readonly List<Frame> frames = [];
    private Stmt? executing;

    private sealed class Frame(
        string name,
        string? file,
        int line,
        Environment? environment,
        bool isFile = false
    )
    {
        public string Name { get; } = name;
        public bool IsFile { get; } = isFile;
        public string? File { get; set; } = file;
        public int Line { get; set; } = line;
        public Environment? Environment { get; set; } = environment;
    }

    /// <summary>Pauses the script at breakpoints and steps; null when not debugging.</summary>
    public Debugger? Debugger { get; set; }

    /// <summary>How many calls deep the script is, counting the script itself as one.</summary>
    internal int FrameDepth => frames.Count;

    // The globals every file starts with: the standard built-ins and whatever the host added.
    private readonly List<Builtin> natives = [.. Builtins.All];

    public Interpreter()
    {
        binding = new GlobalBinding(rootGlobals, 0);
        globals = rootGlobals;
        cells = binding.Cells;
        DefineNatives(rootGlobals);
    }

    /// <summary>Makes a file's globals and cells the ones code reads, and returns those it replaces.</summary>
    private GlobalBinding Use(GlobalBinding next)
    {
        GlobalBinding previous = binding;
        binding = next;
        globals = next.Globals;
        cells = next.Cells;
        return previous;
    }

    /// <summary>The built-ins this interpreter defines in every file: the standard ones and the host's.</summary>
    public IReadOnlyList<Builtin> Natives => natives;

    /// <summary>Adds a built-in, or replaces the one with its name, and defines it in the script's globals.</summary>
    public void AddNative(Builtin builtin)
    {
        int index = natives.FindIndex(b => b.Name == builtin.Name);
        if (index >= 0)
            natives[index] = builtin;
        else
            natives.Add(builtin);

        rootGlobals.Define(builtin.Name, builtin.Value);
    }

    // Standard built-ins the host took away, so using one can say so.
    private readonly HashSet<string> withheld = [];

    /// <summary>
    /// Keeps only the named standard built-ins; the host's own are kept whatever their names.
    /// </summary>
    /// <exception cref="ArgumentException">A name isn't a standard built-in.</exception>
    public void UseBuiltins(IEnumerable<string> names)
    {
        HashSet<string> keep = names.ToHashSet();
        if (keep.FirstOrDefault(name => Builtins.Find(name) == null) is { } unknown)
            throw new ArgumentException($"There is no built-in named '{unknown}'.", nameof(names));

        foreach (
            Builtin builtin in natives
                .Where(b => !keep.Contains(b.Name) && ReferenceEquals(Builtins.Find(b.Name), b))
                .ToList()
        )
        {
            // A script that has put its own value under the name keeps it.
            if (
                rootGlobals.TryGet(builtin.Name, out SmoltObject value)
                && value.IsSameAs(builtin.Value)
            )
                rootGlobals.Remove(builtin.Name);
            natives.Remove(builtin);
            withheld.Add(builtin.Name);
        }

        foreach (
            Builtin builtin in Builtins.All.Where(b =>
                keep.Contains(b.Name) && !natives.Contains(b)
            )
        )
        {
            withheld.Remove(builtin.Name);
            AddNative(builtin);
        }
    }

    /// <summary>What scripts may import. All: scripts and .NET assemblies.</summary>
    public ImportPolicy Imports { get; set; } = ImportPolicy.All;

    /// <summary>
    /// Whether a function checks its hinted parameters as it is entered (see <see cref="HintChecks"/>).
    /// On by default; parameters without hints are never checked.
    /// </summary>
    public bool CheckHints { get; set; } = true;

    /// <summary>True when a global still holds the built-in it started with.</summary>
    public bool IsNative(string name, SmoltObject value) =>
        natives.Any(b => b.Name == name && b.Value.IsSameAs(value));

    /// <summary>The script's globals (not those of the files it imports).</summary>
    public Globals Globals => rootGlobals;

    /// <summary>The globals of the file whose code is running now: the script's, or an imported file's.</summary>
    internal Globals CurrentGlobals => globals;

    /// <summary>Where input() reads lines from.</summary>
    public TextReader Input { get; set; } = TextReader.Null;

    /// <summary>The folder relative file paths start from; null for the current directory.</summary>
    public string? BaseDirectory { get; set; }

    /// <summary>
    /// Whether an expression standing as a statement at the top level of the script prints its
    /// value, as in the REPL: "1 + 2" shows 3. Nil isn't shown, so calls that give nothing stay quiet.
    /// </summary>
    public bool ShowExpressionValues { get; set; }

    /// <summary>Turns a shown value's printed form into the text written; null writes it as it is.</summary>
    public Func<string, string>? FormatValue { get; set; }

    /// <summary>Turns a line help() prints into the text written; null writes its text.</summary>
    public Func<HelpLine, string>? FormatHelp { get; set; }

    /// <summary>The top-level expression statement running now whose value is to be shown.</summary>
    internal ExpressionStmt? showing;

    /// <summary>The source of Random's numbers; Random.seed replaces it.</summary>
    public Random Random { get; set; } = new();

    /// <summary>Where Date, clock() and sleep read the time; the system's unless the host sets one.</summary>
    public TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>Where the Log module's messages go; null drops them.</summary>
    public Action<ScriptLogEntry>? Log { get; set; }

    /// <summary>When set, Random starts again from this seed at the start of each run.</summary>
    public int? Seed { get; set; }

    /// <summary>Where print writes during a run.</summary>
    public TextWriter Output => output;

    /// <summary>The arguments given after the script's name on the command line, for Env.args.</summary>
    public IReadOnlyList<string> Arguments { get; set; } = [];

    /// <summary>Finds the files imports name.</summary>
    public ModuleLocator Locator { get; set; } = ModuleLocator.FromEnvironment();

    /// <summary>
    /// Reads an imported script's text by full path, null when there is no such file; from disk
    /// when null. Also decides whether a script an import names is there to be found.
    /// </summary>
    public Func<string, string?>? Sources { get; set; }

    /// <summary>Scripts the host gave by name, which imports find before the disk.</summary>
    public HostScripts Scripts { get; } = new();

    /// <summary>Where File and Dir may reach; null for anywhere.</summary>
    public ScriptFiles? Files { get; set; }

    /// <summary>The client and the URLs Http may use; null for Smolt's own client and any URL.</summary>
    public ScriptHttp? Http { get; set; }

    /// <summary>Set when the script is stopped.</summary>
    public CancellationToken Cancellation => cancellation;

    public string ResolvePath(string path) =>
        BaseDirectory == null ? Path.GetFullPath(path) : Path.GetFullPath(path, BaseDirectory);

    /// <summary>For input(): shows the prompt and reads a line; nil at the end of input.</summary>
    public SmoltObject ReadLine(string? prompt)
    {
        if (prompt != null)
            output.Write(prompt);

        output.Flush();
        string? line = Input.ReadLine();
        CheckCancelled(null);
        return line == null ? SmoltObject.Nil : new SmoltObject(line);
    }

    /// <summary>
    /// For sleep(): waits that many seconds, ending early, with the usual error, when the script
    /// is stopped or runs out of time.
    /// </summary>
    public void Sleep(SmoltObject seconds)
    {
        double wanted = seconds.IsNumber
            ? seconds.GetNumber()
            : throw new RuntimeError($"sleep needs a number of seconds, not {seconds.Described}.")
            {
                Kind = ErrorKinds.Type,
            };
        if (!(wanted >= 0) || double.IsInfinity(wanted))
            throw new RuntimeError($"sleep needs a number of seconds from 0 up, not {seconds}.")
            {
                Kind = ErrorKinds.Arguments,
            };

        output.Flush();
        TimeSpan wait = TimeSpan.FromMilliseconds(
            Math.Min(wanted * 1000, TimeSpan.MaxValue.TotalMilliseconds / 2)
        );
        if (Time != TimeProvider.System)
        {
            // The host's clock decides when the wait is over, as a test's fake clock moves on.
            try
            {
                Task.Delay(wait, Time, cancellation).Wait(CancellationToken.None);
            }
            catch (AggregateException e) when (e.InnerException is TaskCanceledException) { }
            CheckCancelled(null);
            return;
        }

        // Without timers nothing cancels the wait when the time is up, so it ends there itself.
        bool cut = false;
        if (deadline != 0)
        {
            TimeSpan untilDeadline = System.Diagnostics.Stopwatch.GetElapsedTime(
                System.Diagnostics.Stopwatch.GetTimestamp(),
                deadline
            );
            if (untilDeadline < wait)
            {
                wait = untilDeadline > TimeSpan.Zero ? untilDeadline : TimeSpan.Zero;
                cut = true;
            }
        }

        System.Diagnostics.Stopwatch waited = System.Diagnostics.Stopwatch.StartNew();
        while (waited.Elapsed < wait && !cancellation.IsCancellationRequested)
        {
            // A browser has one thread and can't block it, so it waits by checking the clock.
            if (OperatingSystem.IsBrowser())
                continue;
            TimeSpan left = wait - waited.Elapsed;
            cancellation.WaitHandle.WaitOne(left > OneWait ? OneWait : left);
        }

        CheckCancelled(null);
        if (cut)
            Stop(TimeoutMessage);
    }

    private static readonly TimeSpan OneWait = TimeSpan.FromDays(1);

    public void Reset()
    {
        rootGlobals.Clear();
        Use(new GlobalBinding(rootGlobals, 0));
        environment = null;
        modules.Clear();
        DefineNatives(rootGlobals);
    }

    /// <summary>The script's state now, for <see cref="RestoreState"/>: see <see cref="ScriptState"/>.</summary>
    internal ScriptState TakeState() => ScriptState.Take(rootGlobals, modules, Subscriptions);

    /// <summary>
    /// Puts the script's state back as it was taken, and removes the event subscriptions made
    /// since; false, changing nothing, when one made before has been removed.
    /// </summary>
    internal bool RestoreState(ScriptState state)
    {
        if (!state.CanRestore(Subscriptions))
            return false;

        state.Restore(modules, Subscriptions);
        return true;
    }

    private void DefineNatives(Globals target)
    {
        foreach (Builtin builtin in natives)
            target.Define(builtin.Name, builtin.Value);
    }

    /// <summary>Runs a compiled script without errors. Throws <see cref="RuntimeError"/> on failure.</summary>
    public void Interpret(
        SmoltScript script,
        TextWriter output,
        CancellationToken cancellationToken = default
    )
    {
        Begin(output, cancellationToken);
        if (Seed is { } seed)
            Random = new Random(seed);
        Use(new GlobalBinding(rootGlobals, script.GlobalCount));

        // Imported files are read again on each run, so changes to them are picked up.
        modules.Clear();
        importing.Clear();

        // A script compiled with its path imports from its own folder, and a file importing it back is a cycle.
        if (script.Path != null)
        {
            currentDirectory = Path.GetDirectoryName(script.Path);
            importing.Add(script.Path);
        }

        try
        {
            foreach (Stmt stmt in script.Statements)
            {
                showing = ShowExpressionValues ? stmt as ExpressionStmt : null;
                Execute(stmt);
            }
        }
        catch (RuntimeError error)
        {
            throw Explained(error);
        }
        finally
        {
            End();
        }
    }

    /// <summary>
    /// Runs a compiled script in the script's globals, as after a run, and returns the value of
    /// its last statement if that is an expression; nil otherwise. Files already imported stay imported.
    /// </summary>
    public SmoltObject Evaluate(
        SmoltScript script,
        TextWriter output,
        CancellationToken cancellationToken = default
    )
    {
        Begin(output, cancellationToken);
        Use(new GlobalBinding(rootGlobals, script.GlobalCount));
        try
        {
            SmoltObject value = SmoltObject.Nil;
            foreach (Stmt stmt in script.Statements)
            {
                value = SmoltObject.Nil;
                if (stmt is ExpressionStmt expression)
                    value = Evaluate(expression.Expr);
                else
                    Execute(stmt);
            }

            return value;
        }
        catch (RuntimeError error)
        {
            throw Explained(error);
        }
        finally
        {
            End();
        }
    }

    /// <summary>Calls a function from outside a run, such as one the script defined, with its globals as the run left them.</summary>
    public SmoltObject Call(
        SmoltObject function,
        SmoltObject[] arguments,
        TextWriter output,
        CancellationToken cancellationToken = default
    )
    {
        ISmoltCallable callable = function.AsCallable()
            ?? throw new RuntimeError(
                $"Only functions and classes can be called, not {function.Described}."
            );

        Begin(output, cancellationToken);
        try
        {
            return Invoke(callable, HostCall, arguments.ToList());
        }
        catch (RuntimeError error)
        {
            throw Explained(error);
        }
        finally
        {
            End();
        }
    }

    /// <summary>Where a call made by the host or a module stands in the script: nowhere.</summary>
    private static readonly Token HostCall = new(TokenType.RIGHT_PAREN, ")", null, 0);

    // The thread a run, call or evaluation is on, while it is on it.
    private Thread? scriptThread;

    /// <summary>Whether the script is running on this thread now, so a callback from .NET can run straight away.</summary>
    internal bool IsRunningOnCurrentThread => scriptThread == Thread.CurrentThread;

    /// <summary>
    /// Runs a function when the interpreter isn't running on this thread: waits for it to be free,
    /// then calls the function as the host would. Set by SmoltLang.
    /// </summary>
    internal Func<SmoltObject, SmoltObject[], SmoltObject>? CallWhenIdle { get; set; }

    /// <summary>
    /// Given a handler's failure when it was called from outside the script's run; true when the
    /// host took it (SmoltLang.HandlerFailed), false to throw it into the code that raised the event.
    /// </summary>
    internal Func<ScriptException, string?, bool>? ReportHandlerFailure { get; set; }

    /// <summary>The event subscriptions this interpreter's scripts made with on.</summary>
    internal ScriptSubscriptions Subscriptions { get; } = new();

    /// <summary>Calls a function from .NET code the running script called, on the script's thread.</summary>
    internal SmoltObject CallInline(ISmoltCallable function, SmoltObject[] arguments) =>
        Invoke(function, HostCall, arguments.ToList());

    /// <summary>The interpreter running a script on this thread, if any: printing an instance calls its toString() through it.</summary>
    [ThreadStatic]
    private static Interpreter? running;

    internal static Interpreter? Running => running;

    // The interpreter that was running on this thread when this one began (one running in place
    // inside another's call), put back when this one ends.
    private Interpreter? outerRunning;

    /// <summary>Calls one of an instance's methods for the runtime, as toString() and equals() are.</summary>
    internal SmoltObject CallMethod(
        SmoltInstance instance,
        SmoltFunction method,
        SmoltObject[] arguments
    )
    {
        if (callDepth >= MaxCallDepth)
            throw new RuntimeError("Stack overflow.");

        callDepth++;
        try
        {
            return method.Bind(instance).Call(this, arguments);
        }
        finally
        {
            callDepth--;
        }
    }

    /// <summary>A level of a walk over a nested value (<see cref="Nesting"/>), counted as a call is.</summary>
    internal void EnterLevel(string doing)
    {
        if (callDepth >= MaxCallDepth)
            throw Nesting.TooDeep(doing);

        callDepth++;
    }

    internal void LeaveLevel() => callDepth--;

    /// <summary>Calls an instance's toString(), which must return a string.</summary>
    internal string TextOf(SmoltInstance instance, SmoltFunction method)
    {
        SmoltObject text = CallMethod(instance, method, []);
        return text.IsStr
            ? text.ToString()
            : throw new RuntimeError(
                $"{instance.Class.Name}.toString() must return a string, not {text.Described}."
            );
    }

    private void Begin(TextWriter output, CancellationToken cancellationToken)
    {
        scriptThread = Thread.CurrentThread;
        outerRunning = running == this ? null : running;
        running = this;
        this.output = output;
        StartLimits(cancellationToken);
        environment = null;
        callDepth = 0;
        Use(new GlobalBinding(rootGlobals, 0));
        currentDirectory = BaseDirectory;
        executing = null;
        frames.Clear();
        catching = 0;
        if (Debugger != null)
            frames.Add(new Frame("script", null, 0, null, isFile: true));
    }

    private void End()
    {
        scriptThread = null;
        running = outerRunning;
        outerRunning = null;
        showing = null;
        environment = null;
        returnValue = SmoltObject.Nil;
        timer?.Dispose();
        timer = null;
    }

    /// <summary>For module functions: calls a function the script passed them, while the script runs.</summary>
    public object? Invoke(object function, params object?[] arguments)
    {
        SmoltObject callee = Interop.FromClr(function);
        ISmoltCallable callable = callee.AsCallable()
            ?? throw new RuntimeError(
                $"Only functions and classes can be called, not {callee.Described}."
            );
        return Interop.ToObject(
            Invoke(callable, HostCall, arguments.Select(Interop.FromClr).ToList())
        );
    }

    internal Completion Execute(Stmt stmt)
    {
        // Blocks aren't stopping points: the statements in them are.
        if (Debugger == null)
            return stmt.Compiled is { } compiled
                ? (
                    DoublesOnly
                        ? stmt.CompiledDoubles ?? ClosureCompiler.ForDoubles(stmt)
                        : compiled
                )(this)
                : stmt.Run(this);
        if (stmt is BlockStmt || stmt.Line == 0)
            return stmt.Run(this);

        Stmt? parent = executing;
        executing = stmt;
        Frame top = frames[^1];
        top.Line = stmt.Line;
        top.File = stmt.File;
        top.Environment = environment;
        try
        {
            Debugger.Before(this, stmt, parent);
            return stmt.Run(this);
        }
        catch (RuntimeError error) when (PauseOnError(stmt, error))
        {
            throw; // never reached: the filter only looks
        }
        finally
        {
            executing = parent;
        }
    }

    // Runs in the first pass of the throw, before any finally block or unwinding, so the
    // debugger sees the frames and variables as they were where the error happened.
    private bool PauseOnError(Stmt stmt, RuntimeError error)
    {
        if (!Stopping && error is not ClosingSignal)
            Debugger?.OnError(this, stmt, error, catching > 0);
        return false;
    }

    /// <summary>What the debugger shows when the script pauses before a statement.</summary>
    internal PauseInfo Snapshot(Stmt stmt, string reason)
    {
        List<StackFrameInfo> stack = [];
        for (int i = frames.Count - 1; i >= 0; i--)
        {
            Frame frame = frames[i];
            stack.Add(
                new StackFrameInfo(
                    frame.Name,
                    frame.File,
                    frame.Line,
                    VariableNode.Inspect(LocalsOf(frame.Environment)),
                    frame.IsFile
                )
            );
        }

        return new PauseInfo(
            stmt.File,
            stmt.Line,
            reason,
            stack,
            VariableNode.Inspect(GlobalVariables(globals))
        );
    }

    /// <summary>The named slots of an environment and those around it, innermost first, each name once.</summary>
    private static List<(string Name, SmoltObject Value)> LocalsOf(Environment? environment)
    {
        List<(string, SmoltObject)> locals = [];
        HashSet<string> seen = [];
        for (Environment? env = environment; env != null; env = env.Enclosing)
        {
            for (int slot = 0; slot < env.Values.Length && slot < env.Names.Length; slot++)
            {
                string name = env.Names[slot];
                if (!string.IsNullOrEmpty(name) && name != "base" && seen.Add(name))
                    locals.Add((name, env.Values[slot]));
            }
        }

        return locals;
    }

    /// <summary>A file's global variables, leaving out functions, classes and untouched built-ins.</summary>
    internal List<(string Name, SmoltObject Value)> GlobalVariables(Globals globals)
    {
        List<(string, SmoltObject)> variables = [];
        foreach (string name in globals.Names)
        {
            globals.TryGet(name, out SmoltObject value);
            if (!IsNative(name, value) && !value.IsCallable)
                variables.Add((name, value));
        }

        return variables;
    }

    internal SmoltObject Evaluate(Expr expr) =>
        expr.Compiled is { } compiled
            ? (DoublesOnly ? expr.CompiledDoubles ?? ClosureCompiler.ForDoubles(expr) : compiled)(
                this
            )
            : expr.Evaluate(this);

    /// <summary>
    /// Counts a step against <see cref="MaxSteps"/>, checks <see cref="MaxMemory"/>, and stops if
    /// the script was stopped or ran out of time.
    /// </summary>
    /// <param name="at">The loop or call being run, which a limit's error names as its place.</param>
    internal void CheckCancelled(Token? at)
    {
        if (MaxSteps is { } most && ++steps > most)
            Stop($"The script took more than {most:N0} steps.", at);

        if (
            MaxMemory is { } memory
            && GC.GetAllocatedBytesForCurrentThread() - allocatedAtStart > memory
        )
            Stop(MemoryMessage(memory), at);

        if (cancellation.IsCancellationRequested)
            Stop(StopMessage, at);

        if (deadline != 0 && (++clockChecks & ClockCheckMask) == 0 && PastDeadline)
            Stop(TimeoutMessage, at);
    }

    /// <summary>
    /// Whether a timer can fire while the script runs. In a browser it can't: a timer waits for
    /// the event loop, which a script running on the only thread never gives back. Without
    /// timers, <see cref="Timeout"/> is a deadline that <see cref="CheckCancelled"/> reads on a
    /// clock instead. Tests turn it off to run as a browser does.
    /// </summary>
    internal bool TimersFire { get; set; } = !OperatingSystem.IsBrowser();

    /// <summary>
    /// Whether this interpreter's scripts work out numbers as doubles (<see cref="NumberMode.Double"/>),
    /// which code running them puts in <see cref="SmoltObject.DoublesOnly"/> for its thread.
    /// </summary>
    internal bool DoublesOnly { get; set; }

    // When Timeout is checked on a clock: the Stopwatch timestamp it runs out at, else 0. The
    // clock is read every ClockCheckMask + 1 steps, as reading it costs more than a step.
    private long deadline;
    private long clockChecks;
    private const long ClockCheckMask = 255;

    private bool PastDeadline =>
        deadline != 0 && System.Diagnostics.Stopwatch.GetTimestamp() >= deadline;

    private string TimeoutMessage => $"The script took longer than {Describe(Timeout!.Value)}.";

    // ---- Limits ----

    /// <summary>The longest a run, call or evaluation may take; no limit when null.</summary>
    public TimeSpan? Timeout { get; set; }

    /// <summary>The most loop passes and function calls a run, call or evaluation may make; no limit when null.</summary>
    public long? MaxSteps { get; set; }

    /// <summary>The most characters a run, call or evaluation may write; no limit when null.</summary>
    public long? MaxOutput { get; set; }

    /// <summary>
    /// The most bytes a run, call or evaluation may allocate, counted on its thread (so what the
    /// host code it calls allocates counts too); no limit when null. Allocation only goes up:
    /// memory the garbage collector has since freed still counts.
    /// </summary>
    public long? MaxMemory { get; set; }

    // The bytes the script's thread had allocated when the run began.
    private long allocatedAtStart;

    /// <summary>
    /// For natives about to build a large value in one go: stops the script if allocating about
    /// this many more bytes would take it past <see cref="MaxMemory"/>, before anything is allocated.
    /// </summary>
    /// <param name="at">Where the value is being built; when null, the native's call gives the place.</param>
    internal void Reserve(long bytes, Token? at = null)
    {
        if (
            MaxMemory is { } most
            && GC.GetAllocatedBytesForCurrentThread() - allocatedAtStart + Math.Min(bytes, 1L << 60)
                > most
        )
            Stop(MemoryMessage(most), at);
    }

    /// <inheritdoc/>
    void IScriptContext.Reserve(long bytes) => Reserve(bytes);

    /// <summary>Under a memory limit, reserves room for '+' joining two lists or two strings before it does.</summary>
    private void ReserveForPlus(SmoltObject left, SmoltObject right, Token at)
    {
        if (left.AsList() is { } list)
            Reserve(
                BytesPerItem * ((long)list.Items.Count + (right.AsList()?.Items.Count ?? 1)),
                at
            );
        else if (left.AsString() is { } first && right.AsString() is { } second)
            Reserve(sizeof(char) * ((long)first.Length + second.Length), at);
    }

    /// <summary>How many bytes each item of a list takes: values are held in the list itself.</summary>
    internal static readonly long BytesPerItem = Unsafe.SizeOf<SmoltObject>();

    private static string MemoryMessage(long most) =>
        $"The script used more than {DescribeBytes(most)}.";

    private static string DescribeBytes(long bytes) =>
        bytes switch
        {
            >= 1L << 30 when bytes % (1L << 30) == 0 => $"{bytes >> 30:N0} GB",
            >= 1L << 20 when bytes % (1L << 20) == 0 => $"{bytes >> 20:N0} MB",
            >= 1L << 10 when bytes % (1L << 10) == 0 => $"{bytes >> 10:N0} KB",
            _ => $"{bytes:N0} bytes",
        };

    private long steps;
    private CancellationToken given;
    private CancellationTokenSource? timer;

    // Set when a limit stops the script, so no catch or finally in it carries on.
    private string? stopped;

    /// <summary>True once the script is being stopped, so its try/catch and finally blocks don't run.</summary>
    private bool Stopping => stopped != null || cancellation.IsCancellationRequested;

    private string StopMessage =>
        stopped
        ?? (
            timer?.IsCancellationRequested == true && !given.IsCancellationRequested
                ? TimeoutMessage
                : "Execution cancelled."
        );

    /// <param name="at">Where the script was when it stopped; when null, the call it was in gives the place.</param>
    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    internal void Stop(string reason, Token? at = null)
    {
        stopped ??= reason;
        throw at == null ? new RuntimeError(stopped) : new RuntimeError(at, stopped);
    }

    /// <summary>Ends the script with an exit code (Env.exit): no catch or finally runs.</summary>
    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    internal void Exit(int code)
    {
        ScriptExit exit = new(code);
        stopped ??= exit.Message;
        throw exit;
    }

    /// <summary>Stops the run without throwing, for an exception filter: the error under way ends it, uncaught.</summary>
    internal void MarkStopped(string reason) => stopped ??= reason;

    private static string Describe(TimeSpan time) =>
        time.TotalSeconds >= 1
            ? $"{time.TotalSeconds:0.###} second{(time.TotalSeconds == 1 ? "" : "s")}"
            : $"{time.TotalMilliseconds:0} ms";

    private void StartLimits(CancellationToken cancellationToken)
    {
        steps = 0;
        allocatedAtStart = GC.GetAllocatedBytesForCurrentThread();
        stopped = null;
        given = cancellationToken;
        timer?.Dispose();
        timer = null;
        cancellation = cancellationToken;
        deadline = 0;
        clockChecks = 0;
        if (Timeout is { } clocked && !TimersFire)
            deadline = DeadlineAfter(clocked);
        else if (Timeout is { } limit)
        {
            timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timer.CancelAfter(limit);
            cancellation = timer.Token;
        }

        if (MaxOutput is { } most)
            output = new LimitedWriter(output, most, this);
    }

    private static long DeadlineAfter(TimeSpan limit)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double ticks = Math.Max(limit.TotalSeconds, 0) * System.Diagnostics.Stopwatch.Frequency;
        return ticks >= long.MaxValue - now ? long.MaxValue : now + Math.Max((long)ticks, 1);
    }

    /// <summary>A module that gave up because the script ran out of time says "Execution cancelled."; say why.</summary>
    private RuntimeError Explained(RuntimeError error) =>
        error.Message == "Execution cancelled." && StopMessage != error.Message
            ? error.Retold(StopMessage)
            : error;

    /// <summary>Passes writes on until there have been too many characters, then stops the script.</summary>
    private sealed class LimitedWriter(TextWriter inner, long most, Interpreter interpreter)
        : TextWriter
    {
        private long written;

        public override System.Text.Encoding Encoding => inner.Encoding;

        public override void Write(char value)
        {
            Count(1);
            inner.Write(value);
        }

        public override void Write(string? value)
        {
            Count(value?.Length ?? 0);
            inner.Write(value);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            Count(count);
            inner.Write(buffer, index, count);
        }

        public override void Flush() => inner.Flush();

        private void Count(int characters)
        {
            written += characters;
            if (written > most)
                interpreter.Stop($"The script wrote more than {most:N0} characters.");
        }
    }

    // ---- Statements ----

    public Completion VisitExpression(ExpressionStmt expression)
    {
        SmoltObject value = Evaluate(expression.Expr);
        if (expression == showing && !value.IsNil)
        {
            string text = value.Repr();
            output.WriteLine(FormatValue == null ? text : FormatValue(text));
        }
        return Completion.Normal;
    }

    public Completion VisitVar(VarStmt var)
    {
        SmoltObject value = var.Initializer == null ? SmoltObject.Nil : Evaluate(var.Initializer);
        DefineVariable(var.Slot, var.Name, value);
        return Completion.Normal;
    }

    public Completion VisitFunction(FunctionStmt function)
    {
        DefineVariable(
            function.Slot,
            function.Name,
            new SmoltObject(new SmoltFunction(function, environment, false, binding))
        );
        return Completion.Normal;
    }

    public Completion VisitClass(ClassStmt @class)
    {
        SmoltClass? superclass = null;
        if (@class.Superclass != null)
        {
            superclass = ErrorClass.SuperclassOf(Evaluate(@class.Superclass))
                ?? throw new RuntimeError(@class.Superclass.Name, "Superclass must be a class.");
            if (superclass.IsData)
                throw new RuntimeError(
                    @class.Superclass.Name,
                    $"{superclass.Name} is a data class, so no class can inherit from it."
                )
                {
                    Kind = ErrorKinds.Type,
                };
        }

        Environment? methodClosure = environment;
        if (superclass != null)
        {
            // One-slot scope holding 'base', matching the Resolver.
            methodClosure = new Environment(environment, 1, Environment.BaseNames);
            methodClosure.Values[0] = new SmoltObject(superclass);
        }

        Dictionary<string, SmoltFunction> methods = new();
        Dictionary<string, SmoltFunction> statics = new();
        Dictionary<string, SmoltFunction> setters = new();
        Dictionary<string, SmoltFunction> staticSetters = new();
        foreach (FunctionStmt method in @class.Methods)
        {
            // A getter and its setter share a name, so setters have tables of their own.
            Dictionary<string, SmoltFunction> table = method.IsSetter
                ? method.IsStatic
                    ? staticSetters
                    : setters
                : method.IsStatic
                    ? statics
                    : methods;
            table[method.Name.Lexeme] = new SmoltFunction(
                method,
                methodClosure,
                !method.IsStatic
                    && !method.IsSetter
                    && !method.IsGetter
                    && method.Name.Lexeme == "init",
                binding
            );
        }

        List<ScriptTrait> traits =
            @class.Traits.Count == 0 ? [] : TakeTraits(@class, superclass, methods);

        SmoltClass smoltClass = new(
            @class.Name.Lexeme,
            superclass,
            methods,
            statics,
            setters,
            staticSetters,
            @class.FieldInitializer == null
                ? null
                : new SmoltFunction(@class.FieldInitializer, methodClosure, false, binding)
        )
        {
            Documentation = @class.Documentation,
            Declaration = @class,
            DataFields = @class.IsData ? [.. @class.DataFields.Select(f => f.Lexeme)] : null,
            Traits = traits,
        };
        DefineVariable(@class.Slot, @class.Name, new SmoltObject(smoltClass));
        return Completion.Normal;
    }

    /// <summary>
    /// A field declared in a class body: runs in the class's field initializer, whose scope's
    /// enclosing scope holds 'self', and sets the field directly, as the resolver has made sure
    /// no getter or setter of the class shares its name.
    /// </summary>
    public Completion VisitField(FieldStmt field)
    {
        SmoltObject value = field.Value == null ? SmoltObject.Nil : Evaluate(field.Value);
        environment!.Enclosing!.Values[0].AsSmoltInstance()!.Set(field.Name, value);
        return Completion.Normal;
    }

    /// <summary>Makes the enum and its members, once, and binds it as a class is bound.</summary>
    /// <summary>Makes the trait, its defaults closing over the scope it is declared in, and binds it as a class is bound.</summary>
    public Completion VisitTrait(TraitStmt trait)
    {
        Dictionary<string, SmoltFunction> defaults = new();
        foreach (FunctionStmt method in trait.Methods.Where(m => !m.IsRequired))
            defaults[method.Name.Lexeme] = new SmoltFunction(method, environment, false, binding);

        ScriptTrait made = new(
            trait.Name.Lexeme,
            defaults,
            trait.Methods.Where(m => m.IsRequired).ToList()
        )
        {
            Documentation = trait.Documentation,
        };
        DefineVariable(trait.Slot, trait.Name, new SmoltObject(made));
        return Completion.Normal;
    }

    /// <summary>
    /// Adds the traits' defaults to a class's methods, where the class has none of its own, and
    /// checks that it (or a class it inherits from, or another trait) has every required method.
    /// </summary>
    private List<ScriptTrait> TakeTraits(
        ClassStmt @class,
        SmoltClass? superclass,
        Dictionary<string, SmoltFunction> methods
    )
    {
        List<ScriptTrait> traits = [];
        foreach (Expr expr in @class.Traits)
        {
            Token at = expr is GetExpr get ? get.Name : ((VariableExpr)expr).Name;
            SmoltObject value = Evaluate(expr);
            ScriptTrait trait = value.AsTrait()
                ?? throw new RuntimeError(
                    at,
                    $"A class takes traits after 'with', and {at.Lexeme} is {value.Described}."
                )
                {
                    Kind = ErrorKinds.Type,
                };
            if (traits.Contains(trait))
                throw new RuntimeError(at, $"{@class.Name.Lexeme} takes {trait.Name} twice.")
                {
                    Kind = ErrorKinds.Type,
                };
            traits.Add(trait);
        }

        HashSet<string> own = methods.Keys.ToHashSet();
        Dictionary<string, ScriptTrait> givenBy = new();
        foreach (ScriptTrait trait in traits)
        {
            foreach ((string name, SmoltFunction method) in trait.Defaults)
            {
                if (own.Contains(name))
                    continue;
                if (givenBy.TryGetValue(name, out ScriptTrait? other))
                    throw new RuntimeError(
                        @class.Name,
                        $"{other.Name} and {trait.Name} both give {@class.Name.Lexeme} a '{name}', so it must have its own."
                    )
                    {
                        Kind = ErrorKinds.Type,
                    };
                givenBy[name] = trait;
                methods[name] = method;
            }
        }

        foreach (ScriptTrait trait in traits)
        {
            foreach (FunctionStmt required in trait.Required)
            {
                string name = required.Name.Lexeme;
                if (methods.ContainsKey(name) || superclass?.FindMethod(name) != null)
                    continue;
                throw new RuntimeError(
                    @class.Name,
                    MissingTraitMethod(@class.Name.Lexeme, required, trait.Name)
                )
                {
                    Kind = ErrorKinds.Type,
                };
            }
        }

        return traits;
    }

    /// <summary>The error for a class without a method a trait requires, shared with tooling.</summary>
    internal static string MissingTraitMethod(
        string className,
        FunctionStmt required,
        string trait
    ) =>
        $"{className} doesn't have {required.Name.Lexeme}{Resolver.ParameterList(required)}, which {trait} needs.";

    public Completion VisitEnum(EnumStmt @enum)
    {
        ScriptEnum scriptEnum = new(
            @enum.Name.Lexeme,
            @enum.Members.Select(m => (m.Name.Lexeme, m.Value))
        )
        {
            Documentation = @enum.Documentation,
        };
        DefineVariable(@enum.Slot, @enum.Name, new SmoltObject(scriptEnum));
        return Completion.Normal;
    }

    private void DefineVariable(int slot, Token name, SmoltObject value)
    {
        if (slot >= 0)
            environment!.Values[slot] = value;
        else
            globals.Define(name.Lexeme, value);
    }

    public Completion VisitBlock(BlockStmt block) =>
        ExecuteBlock(
            block.Statements,
            Environment.Scope(environment, block.SlotCount, block.SlotNames)
        );

    public Completion ExecuteBlock(List<Stmt> statements, Environment env)
    {
        Environment? previous = environment;
        environment = env;
        try
        {
            foreach (Stmt stmt in statements)
            {
                Completion completion = Execute(stmt);
                if (completion != Completion.Normal)
                    return completion;
            }

            return Completion.Normal;
        }
        finally
        {
            environment = previous;
        }
    }

    /// <summary>
    /// Fills in the parameters a call left out with their default values, which are code of the
    /// file the function came from and so read that file's globals.
    /// </summary>
    internal void ApplyDefaults(
        List<ParameterDefault?> defaults,
        int given,
        Environment env,
        GlobalBinding? functionGlobals,
        bool[]? named = null
    )
    {
        Environment? previous = environment;
        GlobalBinding previousGlobals = Use(functionGlobals ?? binding);
        environment = env;
        try
        {
            // A "..." parameter has no default: its list is filled in by the caller.
            for (int i = given; i < defaults.Count; i++)
            {
                if (defaults[i] is { } value && named?[i] != true)
                    env.Values[i] = Evaluate(value.Value);
            }
        }
        finally
        {
            environment = previous;
            Use(previousGlobals);
        }
    }

    /// <summary>
    /// What a parameter's hint names, read in the scope the function was declared in, or null
    /// when it names nothing. A plain name is looked up without raising an error, so checking a
    /// hint that names nothing costs no exception.
    /// </summary>
    internal SmoltObject? HintValue(Expr type, Environment? closure, GlobalBinding? functionGlobals)
    {
        if (type is VariableExpr { Depth: >= 0 } local)
            return closure?.Ancestor(local.Depth).Values[local.Slot];

        GlobalBinding hintGlobals = functionGlobals ?? binding;
        if (type is VariableExpr global)
        {
            GlobalCell?[] bound = hintGlobals.Cells;
            if ((uint)global.Slot < (uint)bound.Length && bound[global.Slot] is { } cell)
                return cell.Value;

            return hintGlobals.Globals.Find(global.Name.Lexeme)?.Value;
        }

        // "shapes.Circle": a module's member, read as written.
        Environment? previous = environment;
        GlobalBinding previousGlobals = Use(hintGlobals);
        environment = closure;
        try
        {
            return Evaluate(type);
        }
        catch (RuntimeError) when (!Stopping)
        {
            return null;
        }
        finally
        {
            environment = previous;
            Use(previousGlobals);
        }
    }

    /// <summary>
    /// Runs a function body in its environment and returns the function's result.
    /// <paramref name="functionGlobals"/> are the globals of the file the function came from.
    /// </summary>
    /// <param name="name">For the debugger's call stack: the function's name.</param>
    /// <param name="line">For the debugger's call stack: where the function is declared.</param>
    internal SmoltObject ExecuteFunctionBody(
        List<Stmt> body,
        Environment env,
        GlobalBinding? functionGlobals = null,
        string name = "function",
        int line = 0
    )
    {
        GlobalBinding previousGlobals = Use(functionGlobals ?? binding);
        bool tracked = Debugger != null;
        if (tracked)
            frames.Add(new Frame(name, body.FirstOrDefault()?.File, line, env));

        try
        {
            if (ExecuteBlock(body, env) != Completion.Return)
                return SmoltObject.Nil;

            SmoltObject value = returnValue;
            returnValue = SmoltObject.Nil;
            return value;
        }
        catch (RuntimeError error) when (error.LeftFrame(name))
        {
            throw; // never reached: the filter only adds the function to the error's stack trace
        }
        finally
        {
            Use(previousGlobals);
            if (tracked)
                frames.RemoveAt(frames.Count - 1);
        }
    }

    public Completion VisitImport(ImportStmt import)
    {
        string written = import.Path.Literal!.Value.GetString();
        if (import.DotNet != null)
        {
            DefineVariable(
                import.Slot,
                import.Alias,
                new SmoltObject(new SmoltModule(ImportNamespace(import, written)))
            );
            return Completion.Normal;
        }

        if (Imports == ImportPolicy.None)
            throw new RuntimeError(import.Path, ImportRefusal.AnyFile) { Kind = ErrorKinds.Import };

        string path = Scripts.PathOf(written) ?? LocateImport(import, written);

        if (!modules.TryGetValue(path, out SmoltModule? module))
        {
            if (importing.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                IEnumerable<string> cycle = importing
                    .SkipWhile(p => !string.Equals(p, path, StringComparison.OrdinalIgnoreCase))
                    .Append(path)
                    .Select(Path.GetFileName)!;
                throw new RuntimeError(
                    import.Path,
                    $"These files import each other: {string.Join(" imports ", cycle)}."
                )
                {
                    Kind = ErrorKinds.Import,
                };
            }

            module = ModuleLocator.IsAssembly(path)
                ? LoadAssembly(import, path)
                : RunModule(import, path);
            modules[path] = module;
        }

        DefineVariable(import.Slot, import.Alias, new SmoltObject(module));
        return Completion.Normal;
    }

    /// <summary>The full path of a file an import names, found on disk (or through <see cref="Sources"/>) and allowed.</summary>
    private string LocateImport(ImportStmt import, string written)
    {
        string directory = currentDirectory ?? Directory.GetCurrentDirectory();
        string path = Locator.Find(written, directory, Sources == null ? null : Exists)
            ?? throw new RuntimeError(import.Path, Locator.NotFound(written, directory))
            {
                Kind = ErrorKinds.Import,
            };

        if (!Locator.Allows(path))
            throw new RuntimeError(import.Path, ModuleLocator.Outside(written))
            {
                Kind = ErrorKinds.Import,
            };

        if (ImportRefusal.Of(Imports, written, dotNet: false, path) is { } refused)
            throw new RuntimeError(import.Path, refused) { Kind = ErrorKinds.Import };

        return path;
    }

    /// <summary>'import dotnet "System.Text" as text;': the namespace's public types, when the host allows it.</summary>
    private NativeType ImportNamespace(ImportStmt import, string written)
    {
        if (ImportRefusal.Of(Imports, written, dotNet: true, null) is { } refused)
            throw new RuntimeError(import.Path, refused) { Kind = ErrorKinds.Import };

        return DotNetNamespaces.Find(written)
            ?? throw new RuntimeError(import.Path, DotNetNamespaces.Problem(written)!)
            {
                Kind = ErrorKinds.Import,
            };
    }

    private static SmoltModule LoadAssembly(ImportStmt import, string path)
    {
        try
        {
            return new SmoltModule(AssemblyModules.Load(path));
        }
        catch (ScriptError e)
        {
            throw new RuntimeError(import.Path, e.Message) { Kind = ErrorKinds.Import };
        }
    }

    /// <summary>Whether an import finds a file: an assembly on disk, a script as <see cref="Sources"/> reads it.</summary>
    private bool Exists(string path) =>
        ModuleLocator.IsAssembly(path) ? File.Exists(path) : Read(path, null) != null;

    /// <summary>A script's text through <see cref="Sources"/>, or from disk; null when a reader has no such file.</summary>
    private string? Read(string path, ImportStmt? import)
    {
        try
        {
            return Scripts.Read(path) ?? (Sources == null ? File.ReadAllText(path) : Sources(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (import == null)
                return null;
            throw new RuntimeError(
                import.Path,
                $"Can't read '{import.Path.Literal!.Value.GetString()}': {e.Message}"
            )
            {
                Kind = ErrorKinds.Import,
            };
        }
    }

    /// <summary>Reads, checks and runs an imported file with its own globals.</summary>
    private SmoltModule RunModule(ImportStmt import, string path)
    {
        string source = Read(path, import)
            ?? throw new RuntimeError(
                import.Path,
                $"Can't read '{import.Path.Literal!.Value.GetString()}': there's no such file."
            )
            {
                Kind = ErrorKinds.Import,
            };

        SmoltScript script = SmoltScript.ForImport(path, source);
        if (script.HasErrors)
            throw new ImportError(
                import.Path,
                path,
                script.Diagnostics.Where(d => !d.IsWarning).ToList()
            )
            {
                Kind = ErrorKinds.Import,
            };

        Globals moduleGlobals = new();
        DefineNatives(moduleGlobals);

        Environment? previousEnvironment = environment;
        string? previousDirectory = currentDirectory;
        GlobalBinding previousGlobals = Use(new GlobalBinding(moduleGlobals, script.GlobalCount));
        environment = null;
        currentDirectory = Path.GetDirectoryName(path);
        importing.Add(path);
        if (Debugger != null)
            frames.Add(new Frame(Path.GetFileName(path), path, 0, null, isFile: true));

        try
        {
            foreach (Stmt stmt in script.Statements)
                Execute(stmt);
        }
        catch (RuntimeError error) when (error.LeftFrame(Path.GetFileName(path), import.Keyword))
        {
            throw; // never reached: the filter only adds the file to the error's stack trace
        }
        finally
        {
            if (Debugger != null)
                frames.RemoveAt(frames.Count - 1);
            importing.RemoveAt(importing.Count - 1);
            Use(previousGlobals);
            environment = previousEnvironment;
            currentDirectory = previousDirectory;
        }

        return new SmoltModule(import.Alias.Lexeme, path, moduleGlobals, IsNative);
    }

    public Completion VisitIfStmt(IfStmt ifStatement)
    {
        if (Evaluate(ifStatement.Condition).IsTruthy())
            return Execute(ifStatement.ThenBranch);

        if (ifStatement.ElseBranch != null)
            return Execute(ifStatement.ElseBranch);

        return Completion.Normal;
    }

    public Completion VisitWhile(WhileStmt whileStatement)
    {
        while (true)
        {
            CheckCancelled(whileStatement.Keyword);
            if (!Evaluate(whileStatement.Condition).IsTruthy())
                return Completion.Normal;

            Completion completion = Execute(whileStatement.Body);
            if (
                completion != Completion.Normal
                && LoopExit(completion, whileStatement.Label) is { } exit
            )
                return exit;
        }
    }

    public Completion VisitFor(ForStatement forStatement)
    {
        Environment? previous = environment;
        environment = Environment.Scope(
            environment,
            forStatement.SlotCount,
            forStatement.SlotNames
        );
        try
        {
            if (forStatement.Initializer != null)
                Execute(forStatement.Initializer);

            while (true)
            {
                CheckCancelled(forStatement.Keyword);
                if (forStatement.Condition != null && !Evaluate(forStatement.Condition).IsTruthy())
                    return Completion.Normal;

                Completion completion = Execute(forStatement.Body);
                if (
                    completion != Completion.Normal
                    && LoopExit(completion, forStatement.Label) is { } exit
                )
                    return exit;

                if (forStatement.Increment != null)
                    Execute(forStatement.Increment);
            }
        }
        finally
        {
            environment = previous;
        }
    }

    public Completion VisitForIn(ForInStmt forIn)
    {
        if (RangeItems(forIn.Collection) is { } range)
            return ForInItems(forIn, range, null);

        SmoltObject value = Evaluate(forIn.Collection);
        SmoltObject collection = Iterated(value, forIn.Keyword);
        if (GeneratorOf(collection) is { } generator)
            return ForInGenerator(
                forIn,
                generator,
                OwnsGenerator(forIn.Collection, !collection.IsSameAs(value))
            );

        return ForInItems(
            forIn,
            ItemsOf(collection, forIn.Keyword),
            forIn.Position != null ? collection.AsMap() : null
        );
    }

    /// <summary>
    /// For a loop written over range(...), its numbers without a list of them; null for any other
    /// collection, of which nothing has been evaluated.
    /// </summary>
    private IReadOnlyList<SmoltObject>? RangeItems(Expr collection)
    {
        if (
            collection
                is not CallExpr
                {
                    HasSpread: false,
                    Names: null,
                    Callee: VariableExpr { Name.Lexeme: "range" } callee,
                } call
            || Evaluate(callee).AsCallable() is not NativeMethod.Bound { Method: var method }
            || !ReferenceEquals(method, Library.Range)
        )
            return null;

        SmoltObject[] arguments = [.. call.Arguments.Select(Evaluate)];
        CheckCancelled(call.Paren);
        try
        {
            return method.ArgumentCounts.Contains(arguments.Length)
                ? Library.CountedRange(this, arguments)
                : method.Invoke(this, SmoltObject.Nil, arguments).GetList().Items.ToList(); // says how many it takes
        }
        catch (RuntimeError error) when (error.LeftCall(call.Paren))
        {
            throw; // never reached: the filter gives the error its place
        }
    }

    private Completion ForInItems(ForInStmt forIn, IReadOnlyList<SmoltObject> items, SmoltMap? map)
    {
        Environment? previous = environment;
        // A fresh environment each pass when the body makes closures, so they keep that pass's
        // values; otherwise each pass sets every variable in the one scope.
        Environment? shared = forIn.HasClosures
            ? null
            : Environment.Scope(previous, forIn.SlotCount, forIn.SlotNames);
        try
        {
            for (int position = 0; position < items.Count; position++)
            {
                CheckCancelled(forIn.Keyword);

                environment = shared
                    ?? Environment.Scope(previous, forIn.SlotCount, forIn.SlotNames);
                UnpackPass(forIn, items[position], position, map);

                Completion completion = Execute(forIn.Body);
                if (
                    completion != Completion.Normal
                    && LoopExit(completion, forIn.Label) is { } exit
                )
                    return exit;
            }

            return Completion.Normal;
        }
        finally
        {
            environment = previous;
        }
    }

    /// <summary>
    /// A for loop over a generator: each pass takes its next value, so the loop may end before
    /// it does. When the loop made the generator (<paramref name="owned"/>), ending early closes it.
    /// </summary>
    private Completion ForInGenerator(ForInStmt forIn, Generator generator, bool owned)
    {
        Environment? previous = environment;
        Environment? shared = forIn.HasClosures
            ? null
            : Environment.Scope(previous, forIn.SlotCount, forIn.SlotNames);
        try
        {
            for (int position = 0; ; position++)
            {
                CheckCancelled(forIn.Keyword);
                if (!generator.TryNext(out SmoltObject item))
                    return Completion.Normal;

                environment = shared
                    ?? Environment.Scope(previous, forIn.SlotCount, forIn.SlotNames);
                UnpackPass(forIn, item, position, null);

                Completion completion = Execute(forIn.Body);
                if (
                    completion != Completion.Normal
                    && LoopExit(completion, forIn.Label) is { } exit
                )
                    return exit;
            }
        }
        finally
        {
            environment = previous;
            // Ended by break, return or an error: a generator nothing else holds is closed.
            CloseAbandoned(generator, owned);
        }
    }

    /// <summary>
    /// Sets a for loop's variables for one pass: the item, and with a position name, its
    /// position, or for a map the key and its value.
    /// </summary>
    private void UnpackPass(ForInStmt forIn, SmoltObject item, int position, SmoltMap? map) =>
        UnpackPass(forIn.Position, forIn.Target, item, position, map);

    private void UnpackPass(
        Pattern? positionPattern,
        Pattern target,
        SmoltObject item,
        int position,
        SmoltMap? map
    )
    {
        if (positionPattern == null)
        {
            Unpack(target, item);
            return;
        }

        if (map != null)
        {
            Unpack(positionPattern, item);
            Unpack(target, map.Get(item));
        }
        else
        {
            Unpack(positionPattern, new SmoltObject(position));
            Unpack(target, item);
        }
    }

    /// <summary>
    /// The items a for loop (or a for in a list or map) goes through: a copy, so changing the
    /// collection inside the loop doesn't upset it. A generator is run to its end.
    /// </summary>
    private List<SmoltObject> LoopItems(SmoltObject collection, Token keyword) =>
        ItemsOf(Iterated(collection, keyword), keyword);

    /// <summary>What a for loop goes through: the value itself, or for an instance whose class has iterate(), what that returns.</summary>
    private SmoltObject Iterated(SmoltObject collection, Token keyword)
    {
        if (
            collection.AsSmoltInstance() is not { } instance
            || instance.Class.FindMethod("iterate") is not { } iterate
        )
            return collection;

        collection = Invoke(iterate.Bind(instance), keyword, new List<SmoltObject>());
        if (
            collection.SmoltType
                is not (SmoltType.List or SmoltType.Set or SmoltType.Map or SmoltType.Str)
            && GeneratorOf(collection) == null
        )
            throw new RuntimeError(
                keyword,
                $"{instance.Class.Name}.iterate() must return a list, set, map, string or generator, not {collection.Described}."
            );
        return collection;
    }

    /// <summary>A copy of the items of a list, set, map (its keys), string (its characters), generator or .NET collection.</summary>
    private static List<SmoltObject> ItemsOf(SmoltObject collection, Token keyword)
    {
        if (GeneratorOf(collection) is { } generator)
            return generator.Rest().ToList();

        return collection.SmoltType switch
        {
            SmoltType.List => collection.GetList().Items.ToList(),
            SmoltType.Set => collection.GetSet().Items.ToList(),
            SmoltType.Map => collection.GetMap().Keys.ToList(),
            SmoltType.Str => Library
                .Characters(collection.GetString())
                .Select(c => new SmoltObject(c))
                .ToList(),
            // A .NET object that holds items, such as HttpClient's headers.
            SmoltType.Native when Interop.ItemsOf(collection) is { } held => held,
            _ => throw new RuntimeError(
                keyword,
                $"Can only loop over a list, set, map, string, generator or an instance with iterate(), not {collection.Described}."
            ),
        };
    }

    /// <summary>Runs a for element's body once per item of its collection, each in the loop's scope.</summary>
    private void EachPass(ForElement element, Action body)
    {
        IReadOnlyList<SmoltObject>? range = RangeItems(element.Collection);
        SmoltObject collection = range == null ? Evaluate(element.Collection) : SmoltObject.Nil;
        IReadOnlyList<SmoltObject> items = range ?? LoopItems(collection, element.Keyword);
        SmoltMap? map = element.Position != null ? collection.AsMap() : null;
        Environment? previous = environment;
        Environment? shared = element.HasClosures
            ? null
            : Environment.Scope(previous, element.SlotCount, element.SlotNames);
        try
        {
            for (int position = 0; position < items.Count; position++)
            {
                CheckCancelled(element.Keyword);
                environment = shared
                    ?? Environment.Scope(previous, element.SlotCount, element.SlotNames);
                UnpackPass(element.Position, element.Target, items[position], position, map);
                body();
            }
        }
        finally
        {
            environment = previous;
        }
    }

    /// <summary>Adds a list literal's item: a value, a spread list's items, or what a for or if element gives.</summary>
    private void AddItems(Expr element, List<SmoltObject> into)
    {
        switch (element)
        {
            case ForElement loop:
                EachPass(loop, () => AddItems(loop.Body, into));
                break;
            case IfElement choice:
                if (Evaluate(choice.Condition).IsTruthy())
                    AddItems(choice.Then, into);
                else if (choice.Otherwise != null)
                    AddItems(choice.Otherwise, into);
                break;
            case SpreadExpr spread:
                AddSpread(spread, into);
                break;
            default:
                into.Add(Evaluate(element));
                break;
        }
    }

    /// <summary>Adds a map literal's entry: a key and value, a spread map's entries, or what a for or if element gives.</summary>
    private void AddEntries(MapEntry entry, SmoltMap map)
    {
        if (entry.IsElement)
        {
            AddEntries(entry.Key, map);
            return;
        }

        if (entry.Key is not SpreadExpr spread)
        {
            map.Set(Evaluate(entry.Key), Evaluate(entry.Value));
            return;
        }

        // Later entries win, so { ...defaults, ...options } lets options override defaults.
        SmoltObject value = Evaluate(spread.Value);
        SmoltMap other = value.AsMap()
            ?? throw new RuntimeError(
                spread.Dots,
                $"Only a map can be spread into a map, not {value.Described}."
            );
        foreach (KeyValuePair<SmoltObject, SmoltObject> pair in other.Entries.ToList())
            map.Set(pair.Key, pair.Value);
    }

    private void AddEntries(Expr element, SmoltMap map)
    {
        switch (element)
        {
            case ForElement loop:
                EachPass(loop, () => AddEntries(loop.Body, map));
                break;
            case IfElement choice:
                if (Evaluate(choice.Condition).IsTruthy())
                    AddEntries(choice.Then, map);
                else if (choice.Otherwise != null)
                    AddEntries(choice.Otherwise, map);
                break;
            case MapEntryElement entry:
                AddEntries(entry.Entry, map);
                break;
        }
    }

    public SmoltObject VisitForElement(ForElement element) =>
        throw NotInCollection(element.Keyword);

    public SmoltObject VisitIfElement(IfElement element) => throw NotInCollection(element.Keyword);

    public SmoltObject VisitMapEntryElement(MapEntryElement element) =>
        throw new RuntimeError("A map entry only goes in a map literal.");

    private static RuntimeError NotInCollection(Token keyword) =>
        new(keyword, $"A '{keyword.Lexeme}' like this only goes in a list or map literal.");

    public Completion VisitLetPattern(LetPatternStmt letPattern)
    {
        Unpack(letPattern.Pattern, Evaluate(letPattern.Initializer));
        return Completion.Normal;
    }

    // The items a "[a, b] = value" is assigning, read by its DestructuredItemExprs.
    private SmoltObject[] destructuring = [];

    public SmoltObject VisitDestructureAssign(DestructureAssignExpr destructure)
    {
        SmoltObject value = Evaluate(destructure.Value);
        if (destructure.Keys is { } keys)
            return AssignEach(destructure, value, KeyedItems(destructure, keys, value));

        int needed = destructure.HasRest ? destructure.Targets - 1 : destructure.Targets;
        SmoltObject[] items = value.AsList() is { } list
            ? [.. list.Items]
            : throw new RuntimeError(
                destructure.Bracket,
                $"Expected a list to unpack but got {value.Described}."
            )
            {
                Kind = ErrorKinds.Type,
            };
        if (destructure.HasRest ? items.Length < needed : items.Length != needed)
            throw new RuntimeError(
                destructure.Bracket,
                $"Expected a list of {(destructure.HasRest ? "at least " : "")}{needed} to unpack but got {items.Length}."
            )
            {
                Kind = ErrorKinds.Type,
            };

        return AssignEach(destructure, value, items);
    }

    /// <summary>Runs each of a destructuring's assignments with its items to hand, then gives the value.</summary>
    private SmoltObject AssignEach(
        DestructureAssignExpr destructure,
        SmoltObject value,
        SmoltObject[] items
    )
    {
        SmoltObject[] previous = destructuring;
        destructuring = items;
        try
        {
            foreach (Expr assignment in destructure.Assignments)
                Evaluate(assignment);
        }
        finally
        {
            destructuring = previous;
        }

        return value;
    }

    /// <summary>
    /// "{ name, email: e } = user": each key's value, read from a map or an instance's fields (nil
    /// when missing, as for let), then for "...rest" a map of what wasn't named.
    /// </summary>
    private static SmoltObject[] KeyedItems(
        DestructureAssignExpr destructure,
        IReadOnlyList<string> keys,
        SmoltObject value
    )
    {
        Func<string, SmoltObject> read =
            value.AsMap() is { } map ? key => map.Get(new SmoltObject(key))
            : value.AsSmoltInstance() is { } instance
                ? key => instance.Fields.FirstOrDefault(f => f.Key == key).Value
            : throw new RuntimeError(
                destructure.Bracket,
                $"Expected a map or an instance to unpack but got {value.Described}."
            )
            {
                Kind = ErrorKinds.Type,
            };

        List<SmoltObject> items = keys.Select(read).ToList();
        if (destructure.HasRest)
            items.Add(new SmoltObject(Remainder(keys, value)));
        return [.. items];
    }

    public SmoltObject VisitDestructuredItem(DestructuredItemExpr item) =>
        item.Rest
            ? new SmoltObject(destructuring[item.Index..].ToList())
            : destructuring[item.Index];

    public Completion VisitThrow(ThrowStmt throwStmt)
    {
        SmoltObject value = Evaluate(throwStmt.Value);
        string kind = ErrorKinds.Error;
        if (value.AsNative()?.Value is ErrorValue error)
        {
            error.ThrownAt(throwStmt.Keyword);
            kind = error.Kind;
        }
        else if (value.AsSmoltInstance() is { } instance && ErrorClass.IsError(instance))
        {
            ErrorClass.ThrownAt(instance, throwStmt.Keyword);
            kind = instance.Field("kind").AsString() ?? kind;
        }

        throw new ThrownError(throwStmt.Keyword, value) { Kind = kind };
    }

    public Completion VisitTry(TryStmt tryStmt)
    {
        if (tryStmt.FinallyBody == null)
            return TryCatch(tryStmt);

        Completion completion;
        try
        {
            completion = TryCatch(tryStmt);
        }
        catch (RuntimeError) when (!Stopping)
        {
            // The error goes on after the finally block, unless that returns, breaks or continues.
            Completion instead = Execute(tryStmt.FinallyBody);
            if (instead != Completion.Normal)
                return instead;

            throw;
        }

        // A return's value waits in a field, which calls made by the finally block would overwrite.
        SmoltObject returning = returnValue;
        Completion final = Execute(tryStmt.FinallyBody);
        if (final != Completion.Normal)
            return final;

        returnValue = returning;
        return completion;
    }

    /// <summary>
    /// The body of "using (let name = value) { ... }", then disposing of the value: when the body
    /// ends normally, by return, break or continue, or with an error. A .NET object is disposed
    /// even when the script is stopped; an instance's dispose() isn't run then, as no script
    /// code runs after a stop.
    /// </summary>
    public Completion VisitUsing(UsingStmt usingStmt)
    {
        SmoltObject resource = environment!.Values[usingStmt.Variable.Slot];
        CheckDisposable(resource, usingStmt.Keyword);

        Completion completion;
        try
        {
            completion = Execute(usingStmt.Body);
        }
        catch (RuntimeError)
        {
            Dispose(resource, usingStmt.Keyword);
            throw;
        }

        // A return's value waits in a field, which a dispose() method would overwrite.
        SmoltObject returning = returnValue;
        Dispose(resource, usingStmt.Keyword);
        returnValue = returning;
        return completion;
    }

    private static void CheckDisposable(SmoltObject resource, Token keyword)
    {
        if (
            resource.IsNil
            || resource.AsNative()?.Value is IDisposable or IAsyncDisposable
            || resource.AsSmoltInstance()?.Class.FindMethod("dispose") != null
        )
            return;

        throw new RuntimeError(
            keyword,
            $"using needs something to dispose of: a .NET object that can be disposed, or an instance whose class has dispose(), not {resource.Described}."
        );
    }

    private void Dispose(SmoltObject resource, Token keyword)
    {
        if (resource.AsSmoltInstance() is { } instance)
        {
            if (!Stopping)
                Invoke(
                    instance.Class.FindMethod("dispose")!.Bind(instance),
                    keyword,
                    new List<SmoltObject>()
                );
            return;
        }

        try
        {
            switch (resource.AsNative()?.Value)
            {
                case IDisposable disposable:
                    disposable.Dispose();
                    break;
                case IAsyncDisposable asynchronous:
                    asynchronous.DisposeAsync().AsTask().GetAwaiter().GetResult();
                    break;
            }
        }
        catch (Exception e) when (e is not RuntimeError)
        {
            throw new RuntimeError(keyword, $"Disposing of {resource} failed: {e.Message}")
            {
                Kind = ErrorKinds.Module,
            };
        }
    }

    /// <summary>
    /// The try block, and if it fails, the first catch block whose type and guard fit the error.
    /// When none does, the error goes on as it was.
    /// </summary>
    private Completion TryCatch(TryStmt tryStmt)
    {
        if (tryStmt.Catches.Count == 0)
            return Execute(tryStmt.Body);

        RuntimeError error;

        // Counted so the debugger can tell an error a catch will take from one that ends the run.
        // A typed catch counts too: telling would mean running its guard before the error unwinds.
        catching++;
        try
        {
            return Execute(tryStmt.Body);
        }
        catch (RuntimeError caught) when (!Stopping)
        {
            error = caught;
        }
        finally
        {
            catching--;
        }

        Environment? previous = environment;
        if (ChooseCatch(tryStmt, error, previous) is not { } chosen)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
            return Completion.Normal;
        }

        try
        {
            return Execute(chosen.Body);
        }
        finally
        {
            environment = previous;
        }
    }

    public Completion VisitMatch(MatchStmt match)
    {
        SmoltObject value = Evaluate(match.Subject);

        Environment? previous = environment;
        try
        {
            foreach (MatchArm arm in match.Arms)
            {
                environment = Environment.Scope(previous, arm.SlotCount, arm.SlotNames);
                if (
                    Matches(arm.Pattern, value)
                    && (arm.Guard == null || Evaluate(arm.Guard).IsTruthy())
                )
                    return Execute(arm.Body!);
            }

            return Completion.Normal;
        }
        finally
        {
            environment = previous;
        }
    }

    public SmoltObject VisitMatch(MatchExpr match)
    {
        SmoltObject value = Evaluate(match.Subject);

        Environment? previous = environment;
        try
        {
            foreach (MatchArm arm in match.Arms)
            {
                environment = Environment.Scope(previous, arm.SlotCount, arm.SlotNames);
                if (
                    Matches(arm.Pattern, value)
                    && (arm.Guard == null || Evaluate(arm.Guard).IsTruthy())
                )
                    return Evaluate(arm.Value!);
            }
        }
        finally
        {
            environment = previous;
        }

        throw new RuntimeError(match.Keyword, $"No arm of the match fits {value.Repr()}.");
    }

    /// <summary>Tests a value against a pattern, storing what it binds as it goes.</summary>
    private bool Matches(Pattern pattern, SmoltObject value)
    {
        switch (pattern)
        {
            case WildcardPattern:
                return true;
            case LiteralPattern literal:
                return literal.Value == value;
            case AlternativesPattern alternatives:
                foreach (Pattern alternative in alternatives.Alternatives)
                {
                    if (Matches(alternative, value))
                        return true;
                }

                return false;
            case ComparisonPattern comparison:
                return comparison.Fits(value);
            case BindingPattern binding:
                DefineVariable(binding.Slot, binding.Name, value);
                return true;
            case ListPattern list:
                if (
                    value.AsList() is not { } items
                    || items.Items.Count < list.Required
                    || (list.Rest == null && items.Items.Count > list.Items.Count)
                )
                    return false;
                for (int i = 0; i < list.Items.Count; i++)
                {
                    if (!Matches(list.Items[i], i < items.Items.Count ? items.Items[i] : default))
                        return false;
                }

                return list.Rest == null
                    || Matches(
                        list.Rest,
                        new SmoltObject(new SmoltList(items.Items.Skip(list.Items.Count)))
                    );
            case MapPattern map:
                Func<string, SmoltObject>? read =
                    value.AsMap() is { } entries ? key => entries.Get(new SmoltObject(key))
                    : value.AsSmoltInstance() is { } fields
                        ? key => fields.Fields.FirstOrDefault(f => f.Key == key).Value
                    : null;
                if (read == null)
                    return false;

                foreach (MapPatternEntry entry in map.Entries)
                {
                    if (!Matches(entry.Value, read(entry.KeyText)))
                        return false;
                }

                return map.Rest == null
                    || Matches(map.Rest, new SmoltObject(Remainder(map, value)));
            case ClassPattern { BuiltinType: { } builtin, Fields: null } typed:
                return IsBuiltin(value, builtin) && Matches(typed.Inner, value);
            case ClassPattern @class:
                SmoltObject type = Evaluate(@class.Type);
                if (!type.IsClass)
                    throw new RuntimeError(@class.Name, $"'{@class.Name.Lexeme}' is not a class.");
                if (!IsA(value, type))
                    return false;
                if (@class.Fields is { } patterns && !MatchesFields(@class, patterns, type, value))
                    return false;
                return Matches(@class.Inner, value);
            case ValuePattern expected:
                return Evaluate(expected.Value) == value;
            case DefaultPattern withDefault:
                return Matches(
                    withDefault.Inner,
                    value.IsNil ? Evaluate(withDefault.Value) : value
                );
            default:
                throw new RuntimeError(pattern.Token, "Unknown pattern.");
        }
    }

    /// <summary>"Line(p, 2, _)": each of a data class instance's fields, in order, against its pattern.</summary>
    private bool MatchesFields(
        ClassPattern pattern,
        List<Pattern> patterns,
        SmoltObject type,
        SmoltObject value
    )
    {
        if (type.AsClass() is not { DataFields: { } fields } dataClass)
            throw new RuntimeError(
                pattern.Name,
                $"'{pattern.Name.Lexeme}(...)' matches the fields of a data class, and {pattern.Name.Lexeme} isn't one; use {pattern.Name.Lexeme} name, or {{ field }}."
            )
            {
                Kind = ErrorKinds.Type,
            };

        if (fields.Length != patterns.Count)
            throw new RuntimeError(
                pattern.Name,
                $"{dataClass.Name} has {fields.Length} field{(fields.Length == 1 ? "" : "s")} ({string.Join(", ", fields)}), but the pattern gives {patterns.Count}."
            )
            {
                Kind = ErrorKinds.Arguments,
            };

        // A subclass can't add fields to a data class, so the class's own fields are the instance's.
        SmoltInstance instance = value.AsSmoltInstance()!;
        for (int i = 0; i < patterns.Count; i++)
        {
            SmoltObject field = instance.Fields.FirstOrDefault(f => f.Key == fields[i]).Value;
            if (!Matches(patterns[i], field))
                return false;
        }

        return true;
    }

    /// <summary>
    /// 'value is type': an instance of a Smolt class or of one that inherits from it, or for a
    /// type the host added, a .NET value of that type.
    /// </summary>
    private static bool IsA(SmoltObject value, SmoltObject type) =>
        type.AsHostType() is { } host ? host.Has(value)
        : type.AsScriptEnum() is { } scriptEnum ? scriptEnum.Has(value)
        : type.AsTrait() is { } trait
            ? value.AsSmoltInstance() is { } taker && taker.Class.HasTrait(trait)
        : value.AsSmoltInstance() is { } instance && instance.Class.IsOrInherits(type.GetClass());

    /// <summary>For a map pattern's rest: the map's entries, or the instance's fields, it didn't name.</summary>
    private static SmoltMap Remainder(MapPattern pattern, SmoltObject value) =>
        Remainder(pattern.Entries.Select(e => e.KeyText), value);

    /// <summary>A map's entries, or an instance's fields, other than those named.</summary>
    private static SmoltMap Remainder(IEnumerable<string> keys, SmoltObject value)
    {
        HashSet<string> named = keys.ToHashSet();
        IEnumerable<KeyValuePair<SmoltObject, SmoltObject>> entries = value.AsMap() is { } map
            ? map.Entries
            : value
                .AsSmoltInstance()!
                .Fields.Select(f => KeyValuePair.Create(new SmoltObject(f.Key), f.Value));

        SmoltMap rest = new();
        foreach (KeyValuePair<SmoltObject, SmoltObject> entry in entries)
        {
            if (entry.Key.AsString() is not { } key || !named.Contains(key))
                rest.Set(entry.Key, entry.Value);
        }

        return rest;
    }

    private static string Items(int count) => count == 1 ? "1 item" : $"{count} items";

    /// <summary>Binds a pattern in a for-in loop or "let [a, b] = ...", where it must match.</summary>
    private void Unpack(Pattern pattern, SmoltObject value)
    {
        if (Matches(pattern, value))
            return;

        if (pattern is MapPattern { Entries: var entries })
            throw new RuntimeError(
                pattern.Token,
                value.IsMap || value.IsInstance
                    ? $"The values of {string.Join(", ", entries.Select(e => e.KeyText))} don't fit their patterns."
                    : $"Expected a map or an instance to unpack but got {value.Described}."
            )
            {
                Kind = ErrorKinds.Type,
            };

        if (pattern is ListPattern list)
        {
            string expected =
                list.Rest != null ? $"at least {Items(list.Required)}"
                : list.Required < list.Items.Count ? $"{list.Required} to {Items(list.Items.Count)}"
                : Items(list.Items.Count);
            throw new RuntimeError(
                list.Token,
                value.AsList() is { } items
                    ? $"Expected a list of {expected} to unpack but got {items.Items.Count}."
                    : $"Expected a list of {expected} to unpack but got {value.Described}."
            )
            {
                Kind = ErrorKinds.Type,
            };
        }

        throw new RuntimeError(pattern.Token, $"{value.Repr()} doesn't match the pattern.");
    }

    public Completion VisitReturn(ReturnStmt returnStatement)
    {
        returnValue =
            returnStatement.Value == null ? SmoltObject.Nil : Evaluate(returnStatement.Value);
        if (returnStatement.Check != null && CheckHints)
            HintChecks.CheckReturn(this, returnStatement, returnValue);
        return Completion.Return;
    }

    public Completion VisitBreak(BreakStmt breakStmt)
    {
        pendingLabel = breakStmt.Label?.Lexeme;
        return Completion.Break;
    }

    public Completion VisitContinue(ContinueStmt continueStmt)
    {
        pendingLabel = continueStmt.Label?.Lexeme;
        return Completion.Continue;
    }

    /// <summary>The label of the loop a `break` or `continue` going out names; null for the innermost.</summary>
    internal string? pendingLabel;

    /// <summary>
    /// After a loop's body ended other than normally: null to carry on (a continue for this
    /// loop), or what the loop gives, Normal for a break of this loop, or the break, continue
    /// or return going on out to an enclosing loop or function.
    /// </summary>
    internal Completion? LoopExit(Completion completion, Token? label)
    {
        if (completion == Completion.Return)
            return completion;
        if (pendingLabel != null && pendingLabel != label?.Lexeme)
            return completion;

        pendingLabel = null;
        return completion == Completion.Continue ? null : Completion.Normal;
    }

    // ---- Expressions ----

    public SmoltObject VisitLiteral(LiteralExpr literal) =>
        literal.Value.IsExact && DoublesOnly ? literal.Value.AsDoubleForm() : literal.Value;

    public SmoltObject VisitGrouping(GroupingExpr grouping) => Evaluate(grouping.Expression);

    public SmoltObject VisitVariable(VariableExpr variable) => Read(variable, variable.Name);

    public SmoltObject VisitThis(ThisExpr thisExpr) => Read(thisExpr, thisExpr.Keyword);

    public SmoltObject VisitAssignment(AssignmentExpr assignment)
    {
        SmoltObject value = Evaluate(assignment.Value);
        Write(assignment, assignment.Name, value);
        return value;
    }

    internal SmoltObject Read(VariableReference reference, Token name)
    {
        if (reference.Depth >= 0)
            return environment!.Ancestor(reference.Depth).Values[reference.Slot];

        return Cell(reference, name).Value;
    }

    internal void Write(VariableReference reference, Token name, SmoltObject value)
    {
        if (reference.Depth >= 0)
            environment!.Ancestor(reference.Depth).Values[reference.Slot] = value;
        else
            Cell(reference, name).Value = value;
    }

    /// <summary>A global's cell: the one this file's code bound under the reference's number, or found by name.</summary>
    private GlobalCell Cell(VariableReference reference, Token name)
    {
        int number = reference.Slot;
        GlobalCell?[] bound = cells;
        if ((uint)number < (uint)bound.Length && bound[number] is { } cell)
            return cell;

        return Bind(reference, name);
    }

    private GlobalCell Bind(VariableReference reference, Token name)
    {
        GlobalCell cell = globals.Find(name.Lexeme)
            ?? throw new RuntimeError(
                name,
                withheld.Contains(name.Lexeme)
                    ? $"'{name.Lexeme}' isn't available to this script."
                    : $"Undefined variable '{name.Lexeme}'."
            )
            {
                Kind = ErrorKinds.Name,
            };

        // A reference the Resolver didn't number is looked up by name each time.
        if ((uint)reference.Slot < (uint)cells.Length)
            cells[reference.Slot] = cell;
        return cell;
    }

    public SmoltObject VisitBinary(BinaryExpr binary) =>
        binary.BuiltinType is { } builtin
            ? SmoltObject.FromBool(IsBuiltin(Evaluate(binary.Left), builtin))
            : Apply(binary.Operator, Evaluate(binary.Left), Evaluate(binary.Right));

    /// <summary>`x is number` and the pattern `number n`: as a hint checks, except that nil is only `nil`.</summary>
    private static bool IsBuiltin(SmoltObject value, string type) =>
        type switch
        {
            "nil" => value.IsNil,
            "any" => true,
            _ => !value.IsNil && HintChecks.FitsBuiltin(value, type),
        };

    public SmoltObject VisitCompoundAssign(CompoundAssignExpr compound)
    {
        Token op = compound.Operator;
        // "a ??= b" leaves a that isn't nil as it is, without evaluating b.
        bool coalesce = op.Type == TokenType.QUESTION_QUESTION;
        switch (compound.Target)
        {
            case VariableExpr variable:
            {
                SmoltObject current = Read(variable, variable.Name);
                if (coalesce && !current.IsNil)
                    return current;
                SmoltObject updated = Updated(op, current, compound.Value);
                Write(variable, variable.Name, updated);
                return updated;
            }
            case GetExpr get:
            {
                SmoltObject target = Fields(Evaluate(get.Object), get.Name);
                CheckPrivate(target, get.Name, get.InsideClass);
                SmoltObject current = GetMember(target, get.Name);
                if (coalesce && !current.IsNil)
                    return current;
                SmoltObject updated = Updated(op, current, compound.Value);
                SetMember(target, get.Name, updated);
                return updated;
            }
            case IndexExpr item:
            {
                SmoltObject target = Evaluate(item.Object);
                SmoltObject index = Evaluate(item.Index);
                SmoltObject current = ReadItem(target, index, item.Bracket);
                if (coalesce && !current.IsNil)
                    return current;
                SmoltObject updated = Updated(op, current, compound.Value);
                WriteItem(target, index, updated, item.Bracket);
                return updated;
            }
            case SuperExpr super:
            {
                SmoltObject current = VisitSuper(super);
                if (coalesce && !current.IsNil)
                    return current;
                SmoltObject updated = Updated(op, current, compound.Value);
                SetSuper(super, updated);
                return updated;
            }
            default:
                throw new RuntimeError(op, "Invalid assignment target.");
        }
    }

    /// <summary>A compound assignment's new value: the operator applied, or for ??= the value itself.</summary>
    private SmoltObject Updated(Token op, SmoltObject current, Expr value) =>
        op.Type == TokenType.QUESTION_QUESTION
            ? Evaluate(value)
            : Apply(op, current, Evaluate(value));

    public SmoltObject VisitConditional(ConditionalExpr conditional) =>
        Evaluate(conditional.Condition).IsTruthy()
            ? Evaluate(conditional.ThenValue)
            : Evaluate(conditional.ElseValue);

    /// <summary>Applies an arithmetic or comparison operator; errors are reported at the operator.</summary>
    /// <summary>"item in collection": an item of a list or set, a key of a map, or text in a string.</summary>
    private static bool Contains(SmoltObject collection, SmoltObject item) =>
        collection.SmoltType switch
        {
            SmoltType.List => collection.GetList().Items.Contains(item),
            SmoltType.Set => collection.GetSet().Contains(item),
            SmoltType.Map => collection.GetMap().Has(item),
            SmoltType.Str => item.AsString() is { } text
                ? collection.GetString().Contains(text, StringComparison.Ordinal)
                : throw new RuntimeError(
                    $"'in' a string needs a string on the left, not {item.Described}."
                ),
            _ => throw new RuntimeError(
                $"'in' needs a list, set, map or string on the right, not {collection.Described}."
            ),
        };

    internal SmoltObject Apply(Token @operator, SmoltObject left, SmoltObject right)
    {
        TokenType op = @operator.Type;

        // Fast path: arithmetic and comparison on two numbers.
        if (left.IsNumber && right.IsNumber)
        {
            switch (op)
            {
                case TokenType.PLUS:
                    return SmoltObject.Add(left, right);
                case TokenType.MINUS:
                    return SmoltObject.Subtract(left, right);
                case TokenType.STAR:
                    return SmoltObject.Multiply(left, right);
                case TokenType.SLASH:
                    return SmoltObject.Divide(left, right);
                case TokenType.PERCENT:
                    return SmoltObject.Remainder(left, right);
                // Not ^, which can throw (a power too big to work out), so it goes below for the token.
                // Order is null for NaN, and a null compares false, as NaN does.
                case TokenType.GREATER:
                    return SmoltObject.FromBool(SmoltObject.Order(left, right) > 0);
                case TokenType.GREATER_EQUAL:
                    return SmoltObject.FromBool(SmoltObject.Order(left, right) >= 0);
                case TokenType.LESS:
                    return SmoltObject.FromBool(SmoltObject.Order(left, right) < 0);
                case TokenType.LESS_EQUAL:
                    return SmoltObject.FromBool(SmoltObject.Order(left, right) <= 0);
            }
        }

        if (op == TokenType.PLUS && MaxMemory != null)
            ReserveForPlus(left, right, @operator);

        try
        {
            return op switch
            {
                TokenType.PLUS => left + right,
                TokenType.MINUS => left - right,
                TokenType.STAR => left * right,
                TokenType.SLASH => left / right,
                TokenType.PERCENT => left.Modulus(right),
                TokenType.STAR_STAR => left.Power(right),
                TokenType.AMPERSAND => SmoltObject.BitAnd(left, right),
                TokenType.BAR => SmoltObject.BitOr(left, right),
                TokenType.TILDE => SmoltObject.BitXor(left, right),
                TokenType.LESS_LESS => SmoltObject.ShiftLeft(left, right),
                TokenType.GREATER_GREATER => SmoltObject.ShiftRight(left, right),
                TokenType.GREATER => SmoltObject.FromBool(left > right),
                TokenType.GREATER_EQUAL => SmoltObject.FromBool(left >= right),
                TokenType.LESS => SmoltObject.FromBool(left < right),
                TokenType.LESS_EQUAL => SmoltObject.FromBool(left <= right),
                TokenType.EQUAL_EQUAL => SmoltObject.FromBool(left == right),
                TokenType.BANG_EQUAL => SmoltObject.FromBool(left != right),
                TokenType.IN => SmoltObject.FromBool(Contains(right, left)),
                TokenType.IS => right.IsClass
                    ? SmoltObject.FromBool(IsA(left, right))
                    : throw new RuntimeError(
                        $"The right side of 'is' must be a class, not {right.Described}."
                    )
                    {
                        Kind = ErrorKinds.Type,
                    },
                _ => throw new RuntimeError($"Unknown binary operator '{@operator.Lexeme}'."),
            };
        }
        catch (RuntimeError error) when (error.Token == null)
        {
            throw error.WithToken(@operator);
        }
    }

    public SmoltObject VisitLogical(LogicalExpr logical)
    {
        SmoltObject left = Evaluate(logical.Left);
        bool done = logical.Operator.Type switch
        {
            TokenType.OR => left.IsTruthy(),
            TokenType.QUESTION_QUESTION => !left.IsNil,
            _ => !left.IsTruthy(),
        };
        if (done)
            return left;

        return Evaluate(logical.Right);
    }

    public SmoltObject VisitUnary(UnaryExpr unary)
    {
        if (
            unary.Right is IndexExpr item
            && unary.Operator.Type is TokenType.PLUS_PLUS or TokenType.MINUS_MINUS
        )
            return IncrementItem(unary, item);

        if (
            unary.Right is GetExpr get
            && unary.Operator.Type is TokenType.PLUS_PLUS or TokenType.MINUS_MINUS
        )
            return IncrementMember(unary, get);

        if (
            unary.Right is SuperExpr super
            && unary.Operator.Type is TokenType.PLUS_PLUS or TokenType.MINUS_MINUS
        )
            return IncrementSuper(unary, super);

        SmoltObject right = Evaluate(unary.Right);

        try
        {
            switch (unary.Operator.Type)
            {
                case TokenType.MINUS:
                    return -right;
                case TokenType.BANG:
                    return !right;
                case TokenType.TILDE:
                    return SmoltObject.BitNot(right);
                case TokenType.PLUS_PLUS:
                case TokenType.MINUS_MINUS:
                {
                    // Values are shared, so ++/-- compute a new value and store it.
                    // (C#'s ++/-- also reassign the local, so keep the old value separately.)
                    SmoltObject old = right;
                    SmoltObject updated =
                        unary.Operator.Type == TokenType.PLUS_PLUS ? ++right : --right;
                    VariableExpr variable = (VariableExpr)unary.Right;
                    Write(variable, variable.Name, updated);
                    return unary.IsPostfix ? old : updated;
                }
                default:
                    throw new RuntimeError($"Unknown unary operator '{unary.Operator.Lexeme}'.");
            }
        }
        catch (RuntimeError error) when (error.Token == null)
        {
            throw error.WithToken(unary.Operator);
        }
    }

    /// <summary>list[i]++ and friends: the target and index are evaluated once.</summary>
    private SmoltObject IncrementItem(UnaryExpr unary, IndexExpr item)
    {
        SmoltObject target = Evaluate(item.Object);
        SmoltObject index = Evaluate(item.Index);

        SmoltObject old = ReadItem(target, index, item.Bracket);
        try
        {
            SmoltObject updated = old;
            updated = unary.Operator.Type == TokenType.PLUS_PLUS ? ++updated : --updated;
            WriteItem(target, index, updated, item.Bracket);
            return unary.IsPostfix ? old : updated;
        }
        catch (RuntimeError error) when (error.Token == null)
        {
            throw error.WithToken(unary.Operator);
        }
    }

    /// <summary>obj.field++ and map.key++: the object is evaluated once.</summary>
    private SmoltObject IncrementMember(UnaryExpr unary, GetExpr get)
    {
        SmoltObject target = Fields(Evaluate(get.Object), get.Name);
        CheckPrivate(target, get.Name, get.InsideClass);
        SmoltObject old = GetMember(target, get.Name);
        try
        {
            SmoltObject updated = old;
            updated = unary.Operator.Type == TokenType.PLUS_PLUS ? ++updated : --updated;
            SetMember(target, get.Name, updated);
            return unary.IsPostfix ? old : updated;
        }
        catch (RuntimeError error) when (error.Token == null)
        {
            throw error.WithToken(unary.Operator);
        }
    }

    /// <summary>base.name++: the superclass's getter, then its setter.</summary>
    private SmoltObject IncrementSuper(UnaryExpr unary, SuperExpr super)
    {
        SmoltObject old = VisitSuper(super);
        try
        {
            SmoltObject updated = old;
            updated = unary.Operator.Type == TokenType.PLUS_PLUS ? ++updated : --updated;
            SetSuper(super, updated);
            return unary.IsPostfix ? old : updated;
        }
        catch (RuntimeError error) when (error.Token == null)
        {
            throw error.WithToken(unary.Operator);
        }
    }

    public SmoltObject VisitIndex(IndexExpr indexExpr)
    {
        SmoltObject target = Evaluate(indexExpr.Object);
        if (IsSkipped(target) || indexExpr.Optional && target.IsNil)
            return Skipped;

        return ReadItem(target, Evaluate(indexExpr.Index), indexExpr.Bracket);
    }

    // What a step of an optional chain gives once a "?." has met nil: the steps after it pass it
    // along without running, and the chain turns it into nil. A unique object, never seen by scripts.
    internal static readonly SmoltObject Skipped = new(new SmoltList([]));

    internal static bool IsSkipped(SmoltObject value) => value.IsSameAs(Skipped);

    public SmoltObject VisitOptionalChain(OptionalChainExpr chain)
    {
        SmoltObject value = Evaluate(chain.Expression);
        return IsSkipped(value) ? SmoltObject.Nil : value;
    }

    public SmoltObject VisitIndexSet(IndexSetExpr indexSet)
    {
        SmoltObject target = Evaluate(indexSet.Object);
        SmoltObject index = Evaluate(indexSet.Index);
        SmoltObject value = Evaluate(indexSet.Value);

        WriteItem(target, index, value, indexSet.Bracket);
        return value;
    }

    private const string NotIndexable = "Only lists, maps and strings can be indexed.";

    internal static SmoltObject ReadItem(SmoltObject target, SmoltObject index, Token bracket)
    {
        try
        {
            return target.SmoltType switch
            {
                SmoltType.List => target.GetList().At(index),
                SmoltType.Map => target.GetMap().Get(index),
                SmoltType.Str => Library.CharAt(target.GetString(), index),
                _ => throw new RuntimeError(bracket, NotIndexable),
            };
        }
        catch (RuntimeError error) when (error.Token == null)
        {
            throw error.WithToken(bracket);
        }
    }

    internal static void WriteItem(
        SmoltObject target,
        SmoltObject index,
        SmoltObject value,
        Token bracket
    )
    {
        try
        {
            switch (target.SmoltType)
            {
                case SmoltType.List:
                    target.GetList().Set(index, value);
                    break;
                case SmoltType.Map:
                    target.GetMap().Set(index, value);
                    break;
                case SmoltType.Str:
                    throw new RuntimeError(
                        bracket,
                        "Strings can't be changed; build a new string instead."
                    );
                default:
                    throw new RuntimeError(bracket, NotIndexable);
            }
        }
        catch (RuntimeError error) when (error.Token == null)
        {
            throw error.WithToken(bracket);
        }
    }

    public SmoltObject VisitCall(CallExpr call)
    {
        if (call.Callee is GetExpr get)
            return CallMember(Evaluate(get.Object), get, call);

        return CallValue(Evaluate(call.Callee), call, null);
    }

    /// <summary>"obj.name(...)", the object evaluated.</summary>
    internal SmoltObject CallMember(SmoltObject obj, GetExpr get, CallExpr call)
    {
        SmoltObject callee;
        // For 'text.length()': the property called, so the error can say to leave out the ().
        string? calledProperty = null;
        {
            // "obj.name(...)": as VisitGet, but calling an instance's method needs no bound copy of it.
            if (IsSkipped(obj) || get.Optional && obj.IsNil)
                return Skipped;

            CheckPrivate(obj, get.Name, get.InsideClass);
            if (
                !call.HasSpread
                && call.Names == null
                && obj.AsSmoltInstance() is { } instance
                && instance.PlainMethod(get.Name.Lexeme) is { } method
                && method.ScopeFor(obj) is { } methodScope
            )
            {
                CheckArity(method, call);
                return CallWith(method, call, methodScope);
            }

            // A list, string, number or set method, called with no bound copy of it either.
            if (
                !call.HasSpread
                && call.Names == null
                && LibraryOf(obj)?.Find(get.Name.Lexeme) is { } native
            )
                return CallNative(native, obj, call);

            callee = GetMember(obj, get.Name);
            if (
                !callee.IsCallable
                && (obj.IsMap ? Library.Map : LibraryOf(obj))?.FindProperty(get.Name.Lexeme) != null
            )
                calledProperty = get.Name.Lexeme;
            else if (obj.IsMap && callee.IsNil)
                throw new RuntimeError(
                    get.Name,
                    $"Map has no method '{get.Name.Lexeme}', and the map has no key '{get.Name.Lexeme}'."
                )
                {
                    Kind = ErrorKinds.Member,
                };
        }

        return CallValue(callee, call, calledProperty);
    }

    /// <summary>A call, its callee evaluated.</summary>
    internal SmoltObject CallValue(SmoltObject callee, CallExpr call, string? calledProperty)
    {
        if (IsSkipped(callee))
            return Skipped;

        ISmoltCallable function = callee.AsCallable()
            ?? throw new RuntimeError(
                call.Paren,
                calledProperty != null
                    ? $"'{calledProperty}' is a property, not a method: leave out the (), as in .{calledProperty}."
                    : $"Only functions and classes can be called, not {callee.Described}."
            )
            {
                Kind = ErrorKinds.Type,
            };

        if (call.HasSpread)
            return Invoke(function, call.Paren, Spread(call.Arguments));
        if (call.Names != null)
            return CallNamed(function, call);

        CheckArity(function, call);

        // A Smolt function gets its arguments straight into its scope.
        if (function is IScriptCallable script && script.NewScope() is { } scope)
            return CallWith(script, call, scope);

        int count = call.Arguments.Count;
        if (
            count == 1
            && call.Arguments[0] is BinaryExpr { BuiltinType: null } comparison
            && function is NativeMethod.Bound { Method: var native }
            && ReferenceEquals(native, Library.Assert)
            && IsComparison(comparison.Operator.Type)
        )
            return AssertComparison(comparison, call.Paren);

        SmoltObject[] arguments = count == 0 ? [] : new SmoltObject[count];
        for (int i = 0; i < count; i++)
            arguments[i] = Evaluate(call.Arguments[i]);

        return Invoke(function, call.Paren, arguments);
    }

    private static bool IsComparison(TokenType op) =>
        op
            is TokenType.EQUAL_EQUAL
                or TokenType.BANG_EQUAL
                or TokenType.LESS
                or TokenType.LESS_EQUAL
                or TokenType.GREATER
                or TokenType.GREATER_EQUAL
                or TokenType.IN;

    /// <summary>assert(a == b), with no message: when it fails, the error shows both values.</summary>
    private SmoltObject AssertComparison(BinaryExpr comparison, Token paren)
    {
        SmoltObject left = Evaluate(comparison.Left);
        SmoltObject right = Evaluate(comparison.Right);
        if (Apply(comparison.Operator, left, right).IsTruthy())
            return SmoltObject.Nil;

        throw new RuntimeError(
            paren,
            $"Assertion failed: {Shown(left)} {comparison.Operator.Lexeme} {Shown(right)} is false."
        )
        {
            Kind = ErrorKinds.Assertion,
        };

        static string Shown(SmoltObject value)
        {
            const int most = 200;
            string text = value.Repr();
            return text.Length <= most ? text : text[..most] + "...";
        }
    }

    /// <summary>assertThrows(f): what calling f throws, as a catch receives it; null when it throws nothing.</summary>
    internal SmoltObject? ThrownBy(SmoltObject function)
    {
        Environment? previous = environment;
        // Counted as a try is, so the debugger doesn't take the error for one that ends the run.
        catching++;
        try
        {
            function.AsCallable()!.Call(this, []);
            return null;
        }
        catch (RuntimeError error) when (!Stopping)
        {
            environment = previous;
            return CaughtValue(error);
        }
        finally
        {
            catching--;
        }
    }

    private static NativeType? LibraryOf(SmoltObject value) =>
        value.SmoltType switch
        {
            SmoltType.List => Library.List,
            SmoltType.Str => Library.String,
            SmoltType.Num => Library.Number,
            SmoltType.Set => Library.Set,
            _ => null,
        };

    /// <summary>Calls a library method on a value, as calling the method bound to it would.</summary>
    private SmoltObject CallNative(NativeMethod method, SmoltObject self, CallExpr call)
    {
        int count = call.Arguments.Count;
        if (
            !method.IsVariadic
            && method.ArgumentCounts.Count == 1
            && count != method.ArgumentCounts[0]
        )
            throw new RuntimeError(
                call.Paren,
                RuntimeError.WrongArgumentCount($"{method.ArgumentCounts[0]}", count)
            )
            {
                Kind = ErrorKinds.Arguments,
            };

        SmoltObject[] arguments = count == 0 ? [] : new SmoltObject[count];
        for (int i = 0; i < count; i++)
            arguments[i] = Evaluate(call.Arguments[i]);

        CheckCancelled(call.Paren);
        if (callDepth >= MaxCallDepth)
            throw new RuntimeError(call.Paren, "Stack overflow.");

        callDepth++;
        try
        {
            return method.Invoke(this, self, arguments);
        }
        catch (RuntimeError error) when (error.LeftCall(call.Paren))
        {
            throw; // never reached: the filter gives the error its place and notes the call for its stack trace
        }
        finally
        {
            callDepth--;
        }
    }

    internal static void CheckArity(ISmoltCallable function, CallExpr call)
    {
        int count = call.Arguments.Count;
        if (
            function.Arity != ISmoltCallable.Variadic
            && (count < function.MinArity || count > function.Arity)
        )
        {
            string expected =
                function.MinArity == function.Arity
                    ? $"{function.Arity}"
                    : $"{function.MinArity} to {function.Arity}";
            throw new RuntimeError(call.Paren, RuntimeError.WrongArgumentCount(expected, count))
            {
                Kind = ErrorKinds.Arguments,
            };
        }
    }

    /// <summary>Evaluates a call's arguments into the first slots of the function's scope, then calls it.</summary>
    private SmoltObject CallWith(IScriptCallable function, CallExpr call, Environment scope)
    {
        List<Expr> arguments = call.Arguments;
        for (int i = 0; i < arguments.Count; i++)
            scope.Values[i] = Evaluate(arguments[i]);

        return Invoke(function, call.Paren, scope, arguments.Count);
    }

    /// <summary>
    /// "f(x, timeout: 5)": the arguments given by position go into the first parameters, and each
    /// named one into the parameter of its name; those left out take their defaults.
    /// </summary>
    private SmoltObject CallNamed(ISmoltCallable function, CallExpr call)
    {
        string called = call.Callee switch
        {
            VariableExpr variable => variable.Name.Lexeme,
            GetExpr get => get.Name.Lexeme,
            _ => "The function",
        };
        if (NativeOf(function) is ({ Named: { } namedCall }, var self))
            return CallNativeNamed(namedCall, self, call, called);

        if (
            function is not IScriptCallable script
            || script.Declaration is not { HasRest: false } declaration
            || script.NewScope() is not { } scope
        )
            throw new RuntimeError(
                call.Names!.First(n => n != null)!,
                function is IScriptCallable { Declaration: null }
                    ? $"{called} takes no arguments."
                    : $"{called} can't take named arguments: only functions written in Smolt without a '...' parameter, and the host's .NET methods, can."
            )
            {
                Kind = ErrorKinds.Arguments,
            };

        List<Token> parameters = declaration.Parameters;
        bool[] named = new bool[parameters.Count];
        int positional = 0;
        for (int i = 0; i < call.Arguments.Count; i++)
        {
            int slot;
            if (call.Names![i] is not { } name)
            {
                slot = positional++;
                if (slot >= parameters.Count)
                    throw new RuntimeError(
                        call.Paren,
                        $"Expected at most {parameters.Count} arguments before the named ones but got {positional}."
                    )
                    {
                        Kind = ErrorKinds.Arguments,
                    };
            }
            else
            {
                slot = parameters.FindIndex(p => p.Lexeme == name.Lexeme);
                if (slot < 0)
                    throw new RuntimeError(
                        name,
                        $"{called} has no parameter named '{name.Lexeme}'."
                    )
                    {
                        Kind = ErrorKinds.Arguments,
                    };
                if (slot < positional || named[slot])
                    throw new RuntimeError(name, $"'{name.Lexeme}' is given more than once.")
                    {
                        Kind = ErrorKinds.Arguments,
                    };
                named[slot] = true;
            }

            scope.Values[slot] = Evaluate(call.Arguments[i]);
        }

        for (int i = positional; i < parameters.Count; i++)
        {
            if (!named[i] && declaration.Defaults[i] == null)
                throw new RuntimeError(
                    call.Paren,
                    $"{called} was given no argument for '{parameters[i].Lexeme}'."
                )
                {
                    Kind = ErrorKinds.Arguments,
                };
        }

        return Invoke(script, call.Paren, scope, positional, named);
    }

    /// <summary>The .NET method behind a callable, with what it is called on; null for script code.</summary>
    private static (NativeMethod? Method, SmoltObject Self) NativeOf(ISmoltCallable function) =>
        function switch
        {
            NativeMethod.Bound bound => (bound.Method, bound.Self),
            HostType type => (type.Constructor, SmoltObject.Nil),
            _ => (null, SmoltObject.Nil),
        };

    /// <summary>A .NET method called with named arguments, evaluated in the order written.</summary>
    private SmoltObject CallNativeNamed(
        NativeMethod.NamedCall namedCall,
        SmoltObject self,
        CallExpr call,
        string called
    )
    {
        List<SmoltObject> positional = [];
        List<Token> names = [];
        List<SmoltObject> named = [];
        for (int i = 0; i < call.Arguments.Count; i++)
        {
            SmoltObject value = Evaluate(call.Arguments[i]);
            if (call.Names![i] is { } name)
            {
                names.Add(name);
                named.Add(value);
            }
            else
                positional.Add(value);
        }

        CheckCancelled(call.Paren);
        try
        {
            return namedCall(this, self, [.. positional], names, [.. named], called);
        }
        catch (RuntimeError error) when (error.LeftCall(call.Paren))
        {
            throw; // never reached: the filter gives the error its place
        }
    }

    /// <summary>As <see cref="Invoke(ISmoltCallable, Token, SmoltObject[])"/>, for a Smolt function whose arguments are already in its scope.</summary>
    internal SmoltObject Invoke(
        IScriptCallable function,
        Token paren,
        Environment scope,
        int given,
        bool[]? named = null
    )
    {
        CheckCancelled(paren);
        if (callDepth >= MaxCallDepth)
            throw new RuntimeError(paren, "Stack overflow.");

        callDepth++;
        try
        {
            return function.Run(this, scope, given, named);
        }
        catch (RuntimeError error) when (error.LeftCall(paren))
        {
            throw; // never reached: the filter gives the error its place and notes the call for its stack trace
        }
        finally
        {
            callDepth--;
        }
    }

    /// <summary>Evaluates items in order, putting each "...list"'s items in its place.</summary>
    private List<SmoltObject> Spread(List<Expr> expressions)
    {
        List<SmoltObject> values = new(expressions.Count);
        foreach (Expr expression in expressions)
            AddItems(expression, values);

        return values;
    }

    /// <summary>"...xs": a list's or set's items, added in its place.</summary>
    private void AddSpread(SpreadExpr spread, List<SmoltObject> values)
    {
        SmoltObject value = Evaluate(spread.Value);
        IEnumerable<SmoltObject> items =
            value.AsList()?.Items as IEnumerable<SmoltObject>
            ?? value.AsSet()?.Items
            ?? GeneratorOf(value)?.Rest()
            ?? throw new RuntimeError(
                spread.Dots,
                $"Only a list, a set or a generator can be spread here, not {value.Described}."
            );
        if (MaxMemory != null && items.TryGetNonEnumeratedCount(out int count))
            Reserve(BytesPerItem * ((long)values.Count + count), spread.Dots);
        values.AddRange(items);
    }

    private SmoltObject Invoke(ISmoltCallable function, Token paren, List<SmoltObject> arguments)
    {
        int count = arguments.Count;
        if (
            function.Arity != ISmoltCallable.Variadic
            && (count < function.MinArity || count > function.Arity)
        )
        {
            string expected =
                function.MinArity == function.Arity
                    ? $"{function.Arity}"
                    : $"{function.MinArity} to {function.Arity}";
            throw new RuntimeError(paren, RuntimeError.WrongArgumentCount(expected, count))
            {
                Kind = ErrorKinds.Arguments,
            };
        }

        return Invoke(function, paren, arguments.ToArray());
    }

    private SmoltObject Invoke(ISmoltCallable function, Token paren, SmoltObject[] arguments)
    {
        CheckCancelled(paren);
        if (callDepth >= MaxCallDepth)
            throw new RuntimeError(paren, "Stack overflow.");

        callDepth++;
        try
        {
            return function.Call(this, arguments);
        }
        catch (RuntimeError error) when (error.LeftCall(paren))
        {
            throw; // never reached: the filter gives the error its place and notes the call for its stack trace
        }
        finally
        {
            callDepth--;
        }
    }

    public SmoltObject VisitLambda(LambdaExpression lambda) =>
        new(new LambdaFunction(lambda, environment, binding));

    public SmoltObject VisitGet(GetExpr getExpr)
    {
        SmoltObject obj = Evaluate(getExpr.Object);
        if (IsSkipped(obj) || getExpr.Optional && obj.IsNil)
            return Skipped;

        CheckPrivate(obj, getExpr.Name, getExpr.InsideClass);
        return GetMember(obj, getExpr.Name);
    }

    /// <summary>True for a name only its class may use: it starts with '_' and isn't '_' itself.</summary>
    internal static bool IsPrivateName(string name) => name.Length > 1 && name[0] == '_';

    /// <summary>
    /// '_name' on an instance or class is allowed only in code written inside that class or a
    /// class it inherits from (<paramref name="inside"/>, recorded by the resolver).
    /// </summary>
    internal static void CheckPrivate(SmoltObject obj, Token name, ClassStmt? inside)
    {
        if (!IsPrivateName(name.Lexeme))
            return;

        SmoltClass? owner = obj.AsSmoltInstance()?.Class ?? obj.AsClass();
        if (owner == null)
            return;

        for (SmoltClass? c = owner; c != null; c = c.Superclass)
        {
            if (inside != null && c.Declaration == inside)
                return;
        }

        throw new RuntimeError(name, PrivateMember(name.Lexeme, owner.Name))
        {
            Kind = ErrorKinds.Member,
        };
    }

    /// <summary>The error for using a class's private member from outside it, shared with tooling.</summary>
    public static string PrivateMember(string name, string className) =>
        $"'{name}' is private to {className}.";

    internal SmoltObject GetMember(SmoltObject obj, Token name) =>
        obj.SmoltType switch
        {
            SmoltType.Instance => obj.GetSmoltInstance().Get(name, this),
            SmoltType.Class => obj.AsHostType() is { } type
                ? type.Statics.Get(SmoltObject.Nil, name, this)
            : obj.AsScriptEnum() is { } scriptEnum ? scriptEnum.Get(obj, name)
            : obj.AsTrait() is { } trait
                ? throw new RuntimeError(
                    name,
                    $"{trait.Name} is a trait: its methods are called on an instance of a class that takes it."
                )
                {
                    Kind = ErrorKinds.Member,
                }
            : StaticMember(obj.GetClass(), name),
            SmoltType.Native => obj.AsNative()!.Get(obj, name, this),
            SmoltType.List => Library.List.Get(obj, name, this),
            SmoltType.Str => Library.String.Get(obj, name, this),
            SmoltType.Num => Library.Number.Get(obj, name),
            SmoltType.Set => Library.Set.Get(obj, name, this),
            SmoltType.Map => MapMember(obj, name, this),
            SmoltType.Module => obj.AsModule()!.Get(name, this),
            SmoltType.Enum => (
                obj.AsScriptEnumMember() != null ? Library.ScriptEnumValue : Library.Enum
            ).Get(obj, name, this),
            _ => throw new RuntimeError(name, $"Can't read '{name.Lexeme}' of {obj.Described}.")
            {
                Kind = ErrorKinds.Member,
            },
        };

    /// <summary>
    /// 'map.name': a Map method if there is one by that name (methods win, so 'm.keys' is always
    /// the method), otherwise the value of the key "name", nil if it isn't there.
    /// </summary>
    private static SmoltObject MapMember(SmoltObject map, Token name, Interpreter interpreter) =>
        Library.Map.Has(name.Lexeme)
            ? Library.Map.Get(map, name, interpreter)
            : map.GetMap().Get(new SmoltObject(name.Lexeme));

    public SmoltObject VisitSet(SetExpr setExpr)
    {
        SmoltObject target = Fields(Evaluate(setExpr.Object), setExpr.Name);
        CheckPrivate(target, setExpr.Name, setExpr.InsideClass);
        SmoltObject value = Evaluate(setExpr.Value);
        SetMember(target, setExpr.Name, value);
        return value;
    }

    /// <summary>
    /// The object of 'obj.name = ...', checked before the value is evaluated: an instance, a
    /// map whose key 'name' doesn't share its name with a Map method (that key could be set but
    /// never read back with '.'), a class with a static setter 'name', or a .NET object with a
    /// settable property 'name'.
    /// </summary>
    internal static SmoltObject Fields(SmoltObject target, Token name)
    {
        if (target.AsNative() is { } native)
        {
            return native.Type.FindProperty(name.Lexeme) is { Set: not null }
                ? target
                : throw new RuntimeError(name, NotSettable(native.Type, name.Lexeme))
                {
                    Kind = ErrorKinds.Member,
                };
        }

        if (target.SmoltType == SmoltType.Map && Library.Map.Has(name.Lexeme))
            throw new RuntimeError(
                name,
                $"'{name.Lexeme}' is a Map member; set the key with [\"{name.Lexeme}\"]."
            )
            {
                Kind = ErrorKinds.Member,
            };

        if (target.SmoltType == SmoltType.Class && target.AsClass() is { } smoltClass)
        {
            if (smoltClass.FindStaticSetter(name.Lexeme) != null)
                return target;

            if (smoltClass.FindStatic(name.Lexeme) is { IsGetter: true })
                throw new RuntimeError(name, NoSetter(name)) { Kind = ErrorKinds.Member };
        }

        if (target.AsSmoltInstance() is { IsFrozen: true } data)
            throw new RuntimeError(
                name,
                $"{data.Class.Name} is a data class, so its fields can't change; make a changed copy with .with({{ {name.Lexeme}: value }})."
            )
            {
                Kind = ErrorKinds.Member,
            };

        if (target.SmoltType is not (SmoltType.Instance or SmoltType.Map))
            throw new RuntimeError(
                name,
                $"Can't set '{name.Lexeme}' on {target.Described}: only instances and maps have fields."
            )
            {
                Kind = ErrorKinds.Member,
            };

        return target;
    }

    /// <summary>
    /// 'obj.name = value': a map's key, an instance's setter or field, or a class's static setter.
    /// A getter with no setter makes the property read-only.
    /// </summary>
    internal void SetMember(SmoltObject target, Token name, SmoltObject value)
    {
        switch (target.SmoltType)
        {
            case SmoltType.Map:
                target.GetMap().Set(new SmoltObject(name.Lexeme), value);
                return;
            case SmoltType.Class:
                RunSetter(
                    target.GetClass().FindStaticSetter(name.Lexeme)!.Bind(target),
                    name,
                    value
                );
                return;
            case SmoltType.Native:
                try
                {
                    target.AsNative()!.Type.FindProperty(name.Lexeme)!.Set!(this, target, value);
                }
                catch (RuntimeError error) when (error.Token == null)
                {
                    throw error.WithToken(name);
                }

                return;
        }

        SmoltInstance instance = target.GetSmoltInstance();
        if (instance.Class.HasAccessors)
        {
            if (instance.Class.FindSetter(name.Lexeme) is { } setter)
            {
                RunSetter(setter.Bind(instance), name, value);
                return;
            }

            if (instance.Class.FindMethod(name.Lexeme) is { IsGetter: true })
                throw new RuntimeError(name, NoSetter(name)) { Kind = ErrorKinds.Member };
        }

        instance.Set(name, value);
    }

    private static string NoSetter(Token name) => $"'{name.Lexeme}' has a getter but no setter.";

    /// <summary>Why 'obj.name = ...' can't set a .NET object's member; the editor reports the same.</summary>
    internal static string NotSettable(NativeType type, string name) =>
        type.FindProperty(name) != null ? $"'{name}' is a read-only property of {type.Name}."
        : type.Find(name) != null ? $"'{name}' is a method of {type.Name}, which can't be set."
        : $"{type.Name} has no property '{name}'.";

    /// <summary>'base.name = value' and friends: the superclass's setter, run on 'self'.</summary>
    public SmoltObject VisitSuperSet(SuperSetExpr superSet)
    {
        SmoltObject value = Evaluate(superSet.Value);
        SetSuper(superSet.Target, value);
        return value;
    }

    private void SetSuper(SuperExpr superExpr, SmoltObject value)
    {
        SmoltClass superclass = environment!.Ancestor(superExpr.Depth).Values[
            superExpr.Slot
        ]!.GetClass();
        SmoltObject self = environment.Ancestor(superExpr.Depth - 1).Values[0]!;
        string name = superExpr.Method.Lexeme;

        SmoltFunction? setter = self.IsClass
            ? superclass.FindStaticSetter(name)
            : superclass.FindSetter(name);
        if (setter != null)
        {
            RunSetter(setter.Bind(self), superExpr.Method, value);
            return;
        }

        SmoltFunction? getter = self.IsClass
            ? superclass.FindStatic(name)
            : superclass.FindMethod(name);
        throw new RuntimeError(
            superExpr.Method,
            getter is { IsGetter: true }
                ? NoSetter(superExpr.Method)
                : $"The superclass has no setter '{name}'."
        )
        {
            Kind = ErrorKinds.Member,
        };
    }

    public SmoltObject VisitSuper(SuperExpr superExpr)
    {
        // 'base' is in the scope just outside the one holding 'self'.
        SmoltClass superclass = environment!.Ancestor(superExpr.Depth).Values[
            superExpr.Slot
        ]!.GetClass();
        SmoltObject self = environment.Ancestor(superExpr.Depth - 1).Values[0]!;

        // In a static method, 'self' is a class and 'base' reaches the superclass's statics.
        SmoltFunction method = (
            self.IsClass
                ? superclass.FindStatic(superExpr.Method.Lexeme)
                : superclass.FindMethod(superExpr.Method.Lexeme)
        )
            ?? throw new RuntimeError(
                superExpr.Method,
                (
                    self.IsClass
                        ? superclass.FindStaticSetter(superExpr.Method.Lexeme)
                        : superclass.FindSetter(superExpr.Method.Lexeme)
                ) != null
                    ? NoGetter(superExpr.Method)
                    : $"Undefined property '{superExpr.Method.Lexeme}'."
            )
            {
                Kind = ErrorKinds.Member,
            };

        return Member(method.Bind(self), superExpr.Method);
    }

    internal static string NoGetter(Token name) => $"'{name.Lexeme}' has a setter but no getter.";

    /// <summary>A bound method as a value, or for a getter, the value it returns.</summary>
    internal SmoltObject Member(SmoltFunction bound, Token name) =>
        bound.IsGetter ? Invoke(bound, name, Array.Empty<SmoltObject>()) : new SmoltObject(bound);

    /// <summary>Runs a bound setter, counted as a call so that one assigning its own property ends in "Stack overflow.".</summary>
    private void RunSetter(SmoltFunction bound, Token name, SmoltObject value) =>
        Invoke(bound, name, new[] { value });

    /// <summary>'Class.name': a static method bound to the class, or a static getter's value.</summary>
    private SmoltObject StaticMember(SmoltClass smoltClass, Token name)
    {
        if (smoltClass.FindStatic(name.Lexeme) is { } method)
            return Member(method.Bind(new SmoltObject(smoltClass)), name);

        if (smoltClass.FindStaticSetter(name.Lexeme) != null)
            throw new RuntimeError(name, NoGetter(name)) { Kind = ErrorKinds.Member };

        if (smoltClass.FindMethod(name.Lexeme) != null)
            throw new RuntimeError(
                name,
                $"'{name.Lexeme}' is an instance method; call it on an instance of {smoltClass.Name}."
            );

        throw new RuntimeError(name, $"Undefined property '{name.Lexeme}'.");
    }

    public SmoltObject VisitError(ErrorExpr error) =>
        throw new RuntimeError(error.Token, "Can't run code with syntax errors.");

    public SmoltObject VisitSpread(SpreadExpr spread) =>
        throw new RuntimeError(
            spread.Dots,
            "'...' only goes in a call's arguments, or in a list or map literal."
        );

    public SmoltObject VisitList(ListExpr listExpr)
    {
        if (listExpr.Items.Exists(i => i is SpreadExpr or ForElement or IfElement))
            return new SmoltObject(Spread(listExpr.Items));

        List<SmoltObject> items = new(listExpr.Items.Count);
        foreach (Expr expr in listExpr.Items)
            items.Add(Evaluate(expr));

        return new SmoltObject(items);
    }

    public SmoltObject VisitMap(MapExpr mapExpr)
    {
        SmoltMap map = new();
        foreach (MapEntry entry in mapExpr.Entries)
            AddEntries(entry, map);

        return new SmoltObject(map);
    }
}
