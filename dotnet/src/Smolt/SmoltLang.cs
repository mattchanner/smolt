using System.Reflection;
using Smolt.Ast;
using Smolt.Parser;
using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt;

/// <summary>
/// The tokens, statements and static diagnostics (syntax and scope errors) for a source text.
/// Statements may be partial when there are syntax errors. Symbols is null unless requested.
/// </summary>
public record AnalysisResult(
    IReadOnlyList<Token> Tokens,
    List<Stmt> Statements,
    IReadOnlyList<Diagnostic> Diagnostics,
    SymbolTable? Symbols
)
{
    /// <summary>The source's '//' comments, used as documentation for the declarations below them.</summary>
    public IReadOnlyList<Comment> Comments { get; init; } = [];

    /// <summary>The lines a statement other than a block starts on, in order: where the debugger can pause.</summary>
    public IReadOnlyCollection<int> StatementLines { get; init; } = [];

    /// <summary>
    /// The line a breakpoint on <paramref name="line"/> stops on: that line when a statement
    /// starts there, otherwise the next line that has one; null when none starts on or after it.
    /// </summary>
    public int? BreakpointLine(int line)
    {
        foreach (int statementLine in StatementLines)
        {
            if (statementLine >= line)
                return statementLine;
        }

        return null;
    }

    /// <summary>Whether there are errors, as opposed to warnings only, which don't stop a script running.</summary>
    public bool HasErrors => Diagnostics.Any(d => !d.IsWarning);

    /// <summary>Each "print x" written the old way, which the quick fix rewrites as "print(x)".</summary>
    public IReadOnlyList<OldFormPrint> OldFormPrints { get; init; } = [];

    /// <summary>Each `lambda (x) { ... }` written the old way, which the quick fix rewrites as an arrow.</summary>
    public IReadOnlyList<OldFormLambda> OldFormLambdas { get; init; } = [];

    /// <summary>Each 'not' used as an operator, which the quick fix rewrites as '!'.</summary>
    public IReadOnlyList<WrongNot> WrongNots { get; init; } = [];

    /// <summary>How many global names the resolved statements use; 0 when they weren't resolved.</summary>
    internal int GlobalCount { get; init; }

    /// <summary>
    /// The functions declared at the top level, with "fun" or as a "let" holding a lambda, in the
    /// order they are declared: their parameters, defaults, rest parameter and hints. With syntax
    /// errors, those that parsed.
    /// </summary>
    public IReadOnlyList<ScriptFunction> Functions => functions ??= ScriptFunction.Of(Statements);

    private IReadOnlyList<ScriptFunction>? functions;
}

/// <summary>
/// Entry point for running Smolt: scans, parses, resolves and interprets source text,
/// writing program output and error messages to the supplied writers and recording
/// every error in <see cref="Diagnostics"/>.
/// Global state persists between <see cref="Run(string, CancellationToken)"/> calls (REPL style) until <see cref="Reset"/>.
/// One run, call or evaluation at a time per instance: use one SmoltLang per script running at
/// the same time. A <see cref="SmoltScript"/> from <see cref="Compile(string)"/> can be run by any of them.
/// </summary>
public sealed partial class SmoltLang
{
    private readonly Interpreter interpreter = new();
    private readonly TextWriter? output;
    private readonly TextWriter? errors;
    private readonly TextReader? input;
    private readonly List<Diagnostic> diagnostics = [];

    /// <summary>Writes to whatever Console.Out / Console.Error are at the time of each run.</summary>
    public SmoltLang()
        : this(null, null) { }

    /// <param name="input">
    /// Where input() reads from; when null, Console.In, or nothing (input() gives nil) where there
    /// is no console input, as in a browser.
    /// </param>
    public SmoltLang(TextWriter? output, TextWriter? errors, TextReader? input = null)
    {
        this.output = output;
        this.errors = errors;
        this.input = input;
        interpreter.CallWhenIdle = CallWhenIdle;
        interpreter.Log = entry => Errors.WriteLine(entry);
        interpreter.ReportHandlerFailure = ReportHandlerFailure;
        interpreter.MaxCallDepth = MaxCallDepth;
    }

    /// <summary>
    /// This library's version, "0.16.0": its informational version without the "+commit" the
    /// SDK appends. The command line and the library are released together, with one version.
    /// </summary>
    public static string Version { get; } =
        (
            typeof(SmoltLang)
                .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion
            ?? typeof(SmoltLang).Assembly.GetName().Version?.ToString(3)
            ?? "0.0.0"
        ).Split('+')[0];

    /// <summary>The deepest a script may call on a script thread, unless <see cref="MaxCallDepth"/> is set.</summary>
    public const int DefaultMaxCallDepth = Interpreter.DefaultMaxCallDepth;

    /// <summary>
    /// The deepest a script may call when it runs in place (<see cref="RunInPlace"/>), unless
    /// <see cref="MaxCallDepth"/> is set: what a browser's stack holds, with room to spare.
    /// </summary>
    public const int InPlaceMaxCallDepth = 250;

    private bool runInPlace = OperatingSystem.IsBrowser();
    private int? maxCallDepth;

    /// <summary>
    /// Whether runs, calls and evaluations happen on the caller's own thread, which they block,
    /// instead of on one of the large-stack threads Smolt keeps for scripts; the async methods then
    /// finish before they return. On by default in a browser, which has only the one thread. The
    /// caller's stack is much smaller, so scripts can't call as deep: see <see cref="MaxCallDepth"/>.
    /// </summary>
    public bool RunInPlace
    {
        get => runInPlace;
        set
        {
            runInPlace = value;
            interpreter.MaxCallDepth = MaxCallDepth;
        }
    }

    /// <summary>
    /// How deep a script's calls may go before it stops with "Stack overflow.":
    /// <see cref="DefaultMaxCallDepth"/> (10,000) unless it runs in place, where it is
    /// <see cref="InPlaceMaxCallDepth"/>. Each level of a list, set or map that printing, ==,
    /// Json.stringify or a conversion to .NET goes into counts as a call too, so a value nested
    /// deeper, or one that holds itself, is an error ("The value is nested too deeply to
    /// print."). A deeper limit than the thread's stack holds ends the process instead of the
    /// script, so raise it in place only on a thread with a larger stack.
    /// </summary>
    public int MaxCallDepth
    {
        get => maxCallDepth ?? (runInPlace ? InPlaceMaxCallDepth : DefaultMaxCallDepth);
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            maxCallDepth = value;
            interpreter.MaxCallDepth = value;
        }
    }

    /// <summary>What input() reads when the host gave nothing: the console's input, where there is one.</summary>
    private TextReader Input => input ?? (HasConsoleInput ? Console.In : TextReader.Null);

    private static bool HasConsoleInput =>
        !OperatingSystem.IsBrowser() && !OperatingSystem.IsWasi();

    /// <summary>Pauses runs at breakpoints and steps; null when not debugging.</summary>
    public Debugger? Debugger
    {
        get => interpreter.Debugger;
        set => interpreter.Debugger = value;
    }

    /// <summary>
    /// Whether a top-level expression statement prints its value, as the REPL does: "1 + 2"
    /// shows 3, and a string shows in quotes. Nil isn't shown.
    /// </summary>
    public bool ShowExpressionValues
    {
        get => interpreter.ShowExpressionValues;
        set => interpreter.ShowExpressionValues = value;
    }

    /// <summary>
    /// With <see cref="ShowExpressionValues"/>, turns a value's printed form ("[1, \"two\"]")
    /// into the text written to the output: the command line colours it. Null writes it as it is.
    /// </summary>
    public Func<string, string>? FormatValue
    {
        get => interpreter.FormatValue;
        set => interpreter.FormatValue = value;
    }

    /// <summary>
    /// Turns each error or warning reported into the text written to the error writer: the
    /// command line colours it and adds the line of source. Null writes
    /// <see cref="Diagnostic.ToString"/>. <see cref="Diagnostics"/> is unaffected.
    /// </summary>
    public Func<Diagnostic, string>? FormatDiagnostic { get; set; }

    /// <summary>
    /// Turns each line help() prints, which says whether it is a heading, code or prose, into
    /// the text written: the command line colours them. Null writes <see cref="HelpLine.Text"/>.
    /// </summary>
    public Func<HelpLine, string>? FormatHelp
    {
        get => interpreter.FormatHelp;
        set => interpreter.FormatHelp = value;
    }

    /// <summary>The folder relative paths given to File start from; the current directory when null.</summary>
    public string? BaseDirectory { get; set; }

    /// <summary>The arguments given after the script's name on the command line, for Env.args.</summary>
    public IReadOnlyList<string> Arguments
    {
        get => interpreter.Arguments;
        set => interpreter.Arguments = value;
    }

    /// <summary>
    /// The clock Date.now, local and today, clock() and sleep read: the system's by default. A
    /// host's tests set a fake one (such as FakeTimeProvider) to run rules at a chosen time;
    /// sleep then waits for that clock to move on.
    /// </summary>
    public TimeProvider Time
    {
        get => interpreter.Time;
        set => interpreter.Time = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Where the script's Log.debug, info, warn and error messages go: the host's logger, for
    /// instance. By default each is written to the error writer as "warn: message key=value";
    /// null drops them.
    /// </summary>
    public Action<ScriptLogEntry>? Log
    {
        get => interpreter.Log;
        set => interpreter.Log = value;
    }

    /// <summary>
    /// When set, Random starts again from this seed at the start of each run, so a run can be
    /// repeated exactly; a script's own Random.seed(n) still replaces it for the rest of the run.
    /// </summary>
    public int? Seed
    {
        get => interpreter.Seed;
        set => interpreter.Seed = value;
    }

    /// <summary>
    /// Where the script's File and Dir may reach: <c>ScriptFiles.Within(folder, readOnly)</c>
    /// keeps them in one folder, and may forbid writing. Null (the default) is anywhere. It
    /// doesn't confine Shell, which runs other programs: leave Shell out of a confined script's
    /// built-ins.
    /// </summary>
    public ScriptFiles? Files
    {
        get => interpreter.Files;
        set => interpreter.Files = value;
    }

    /// <summary>
    /// The client Http and OAuth send through, and the URLs they may reach. Null (the default)
    /// is Smolt's own client and any http or https URL.
    /// </summary>
    public ScriptHttp? Http
    {
        get => interpreter.Http;
        set => interpreter.Http = value;
    }

    /// <summary>Finds the files imports name: by default in the user's modules folder and on SMOLT_PATH as well.</summary>
    public ModuleLocator Locator
    {
        get => interpreter.Locator;
        set => interpreter.Locator = value;
    }

    /// <summary>
    /// Reads the scripts imports name, by full path: the text, or null when there is no such
    /// file. Null (the default) reads them from disk. A host sets it to run a script against
    /// drafts that aren't saved, such as <see cref="ScriptSources.Overlay"/> gives, without
    /// copying files; <see cref="LanguageServiceFor"/> reads imports through it too. Assemblies
    /// are always loaded from disk.
    /// </summary>
    public Func<string, string?>? Sources
    {
        get => interpreter.Sources;
        set => interpreter.Sources = value;
    }

    private TextWriter Output => output ?? Console.Out;
    private TextWriter Errors => errors ?? Console.Error;

    /// <summary>
    /// Errors from the most recent <see cref="Run(string, CancellationToken)"/>, and warnings
    /// (<see cref="Diagnostic.IsWarning"/>), which didn't stop it running.
    /// </summary>
    public IReadOnlyList<Diagnostic> Diagnostics => diagnostics;

    public bool HasError => diagnostics.Any(d => d.Kind != DiagnosticKind.Runtime && !d.IsWarning);

    public bool HasRuntimeError => diagnostics.Any(d => d.Kind == DiagnosticKind.Runtime);

    /// <summary>
    /// The exit code the most recent run ended with through <c>Env.exit(code)</c>; null when it
    /// ran to its end or stopped with an error. An exit is not an error: it reports nothing.
    /// </summary>
    public int? ExitCode { get; private set; }

    /// <summary>Clears all global state and diagnostics, and removes the script's event handlers (<see cref="Unsubscribe"/>).</summary>
    public void Reset()
    {
        Unsubscribe();
        interpreter.Reset();
        diagnostics.Clear();
    }

    public void Run(string source, CancellationToken cancellationToken = default)
    {
        diagnostics.Clear();
        Exclusively(() => RunOnScriptThread(CompileOnCurrentThread(source), cancellationToken));
    }

    /// <summary>
    /// Runs a compiled script in this SmoltLang's globals, as <see cref="Run(string, CancellationToken)"/>
    /// runs source: a script with errors reports them and runs nothing. The script isn't changed,
    /// so other SmoltLangs may run it at the same time.
    /// </summary>
    public void Run(SmoltScript script, CancellationToken cancellationToken = default)
    {
        diagnostics.Clear();
        Exclusively(() => RunOnScriptThread(script, cancellationToken));
    }

    /// <summary>
    /// Runs a script on its own thread and completes when it finishes, so the caller isn't
    /// blocked; errors are in <see cref="Diagnostics"/> as for <see cref="Run(string, CancellationToken)"/>.
    /// </summary>
    public Task RunAsync(string source, CancellationToken cancellationToken = default)
    {
        diagnostics.Clear();
        return ExclusivelyAsync(() =>
            RunOnScriptThread(CompileOnCurrentThread(source), cancellationToken)
        );
    }

    /// <summary>As <see cref="Run(SmoltScript, CancellationToken)"/>, without blocking the caller.</summary>
    public Task RunAsync(SmoltScript script, CancellationToken cancellationToken = default)
    {
        diagnostics.Clear();
        return ExclusivelyAsync(() => RunOnScriptThread(script, cancellationToken));
    }

    private void RunOnScriptThread(SmoltScript script, CancellationToken cancellationToken)
    {
        ExitCode = null;
        foreach (Diagnostic diagnostic in script.Diagnostics)
            Report(diagnostic);

        if (script.HasErrors)
            return;

        // Warnings were reported above, and the script runs anyway.
        try
        {
            interpreter.Input = Input;
            interpreter.BaseDirectory = BaseDirectory;
            interpreter.Interpret(script, Output, cancellationToken);
        }
        catch (ScriptExit exit)
        {
            ExitCode = exit.Code;
        }
        catch (RuntimeError error)
        {
            foreach (Diagnostic diagnostic in DiagnosticsOf(error))
                Report(diagnostic);
        }
        finally
        {
            Output.Flush();
        }
    }

    /// <summary>
    /// The script's global variables and their current values, such as after a run. Functions,
    /// classes and untouched built-ins are left out. Don't call this while a run is in progress.
    /// </summary>
    public IReadOnlyList<VariableNode> InspectGlobals()
    {
        return VariableNode.Inspect(interpreter.GlobalVariables(interpreter.Globals));
    }

    /// <summary>
    /// Whether source typed at the REPL is a whole entry, or the user is still typing it: an
    /// open bracket or string, or a line that ends where more must follow ("1 +", "if (x)",
    /// "x."), means more lines are coming. An entry with a mistake elsewhere is complete, so
    /// it runs and the mistake is reported.
    /// </summary>
    public static bool IsComplete(string source)
    {
        bool complete = true;
        RunWithLargeStack(() =>
        {
            DiagnosticCollector collector = new();
            List<Token> tokens = new Scanner(source, collector).ScanTokens();

            int depth = 0;
            foreach (Token token in tokens)
            {
                if (
                    token.Type
                    is TokenType.LEFT_PAREN
                        or TokenType.LEFT_SQUARE
                        or TokenType.LEFT_BRACE
                )
                    depth++;
                else if (
                    token.Type
                    is TokenType.RIGHT_PAREN
                        or TokenType.RIGHT_SQUARE
                        or TokenType.RIGHT_BRACE
                )
                    depth--;
            }

            if (
                depth > 0
                || collector.Diagnostics.Any(d =>
                    d.Message is "Unterminated string."
                    || d.Message.StartsWith(
                        "Expect '}' to end the string",
                        StringComparison.Ordinal
                    )
                )
            )
            {
                complete = false;
                return;
            }

            new Parser.Parser(tokens, collector).Parse();
            complete = !collector.Diagnostics.Any(d => d.Where == " at end");
        });
        return complete;
    }

    /// <summary>
    /// Scans, parses and resolves source once, for running any number of times with
    /// <see cref="Run(SmoltScript, CancellationToken)"/>, in any SmoltLang and on any thread.
    /// Mistakes don't throw: they are the script's <see cref="SmoltScript.Diagnostics"/>, as
    /// <see cref="Check"/> gives them, and running it reports them instead of running.
    /// </summary>
    public static SmoltScript Compile(string source) => Compile(source, null);

    /// <summary>
    /// As <see cref="Compile(string)"/>, for a script saved at <paramref name="path"/>: its errors,
    /// at compile time and at run time, name the file (<see cref="Diagnostic.File"/>), as errors in
    /// the files it imports do, and its imports are found from its own folder.
    /// </summary>
    /// <param name="path">Where the script is saved; null for none, as <see cref="Compile(string)"/>.</param>
    public static SmoltScript Compile(string source, string? path)
    {
        string? file = path == null ? null : System.IO.Path.GetFullPath(path);
        SmoltScript? script = null;
        RunWithLargeStack(() => script = CompileOnCurrentThread(source, file));
        return script!;
    }

    private static SmoltScript CompileOnCurrentThread(string source, string? file = null) =>
        new(source, AnalyzeOnCurrentThread(source, collectSymbols: false, file), file);

    /// <summary>Reports syntax and scope errors without running anything.</summary>
    public IReadOnlyList<Diagnostic> Check(string source) => Analyze(source).Diagnostics;

    /// <summary>
    /// Scans, parses and resolves source text without running it, and builds its symbol table.
    /// Even with syntax errors, whatever parsed is resolved so tooling has symbols to work with.
    /// </summary>
    /// <param name="file">For an imported file: its full path, which its tokens and errors carry.</param>
    public static AnalysisResult Analyze(string source, string? file = null)
    {
        AnalysisResult? result = null;
        RunWithLargeStack(() =>
            result = AnalyzeOnCurrentThread(source, collectSymbols: true, file)
        );
        return result!;
    }

    /// <summary>Analysis for running an imported file, whose tokens carry its path.</summary>
    internal static AnalysisResult AnalyzeForRun(string source, string file) =>
        AnalyzeOnCurrentThread(source, collectSymbols: false, file);

    private static AnalysisResult AnalyzeOnCurrentThread(
        string source,
        bool collectSymbols,
        string? file = null
    )
    {
        DiagnosticCollector collector = new();

        Scanner scanner = new(source, collector, file);
        List<Token> tokens = scanner.ScanTokens();
        Parser.Parser parser = new(tokens, collector);
        List<Stmt> statements = parser.Parse();
        DocComments.Attach(statements, scanner.Comments);

        bool syntaxErrors = collector.Diagnostics.Any(d => !d.IsWarning);
        SymbolTable? symbols = collectSymbols ? new SymbolTable() : null;
        int globalCount = 0;

        if (!syntaxErrors || collectSymbols)
        {
            // Scope errors in a partial tree are mostly noise, so only report them for clean parses.
            IReporter reporter = syntaxErrors ? new DiagnosticCollector() : collector;
            Resolver resolver = new(reporter, symbols)
            {
                Resolved = collectSymbols || !ClosureCompiler.Enabled ? null : [],
            };
            resolver.Resolve(statements);
            symbols?.LinkGlobals();
            globalCount = resolver.GlobalCount;
            // Only a tree that will run: one with errors never does, and tooling never runs it.
            if (resolver.Resolved != null && !collector.Diagnostics.Any(d => !d.IsWarning))
                ClosureCompiler.Compile(resolver.Resolved);
        }

        return new AnalysisResult(tokens, statements, collector.Diagnostics, symbols)
        {
            Comments = scanner.Comments,
            StatementLines = parser.StatementLines,
            OldFormPrints = parser.OldFormPrints,
            OldFormLambdas = parser.OldFormLambdas,
            WrongNots = parser.WrongNots,
            GlobalCount = globalCount,
        };
    }

    private void Report(Diagnostic diagnostic)
    {
        diagnostics.Add(diagnostic);
        Errors.WriteLine(FormatDiagnostic?.Invoke(diagnostic) ?? diagnostic.ToString());
    }

    /// <summary>What a runtime error reports: an import's own errors first, then the error.</summary>
    private static IEnumerable<Diagnostic> DiagnosticsOf(RuntimeError error)
    {
        if (error is ImportError import)
        {
            foreach (Diagnostic diagnostic in import.Diagnostics)
                yield return diagnostic;
        }

        Token? token = error.Token;
        (IReadOnlyList<ScriptStackFrame> trace, int omitted) = ScriptStackFrame.Trimmed(
            error.ScriptFrames()
        );
        yield return new Diagnostic(
            DiagnosticKind.Runtime,
            token?.Line ?? 0,
            token?.Column ?? 0,
            token?.Lexeme.Length ?? 0,
            error.Message
        )
        {
            File = token?.File,
            StackTrace = trace,
            OmittedFrames = omitted,
        };
    }

    // 1 while a run, call or evaluation is in progress: a SmoltLang does one thing at a time.
    private int busy;

    /// <summary>Runs on the script thread, refusing to start while something else runs.</summary>
    private void Exclusively(Action action)
    {
        if (Interlocked.Exchange(ref busy, 1) == 1)
            throw new InvalidOperationException(
                "This SmoltLang is already running a script; use one per script that runs at the same time."
            );

        try
        {
            RunHere(InNumberMode(action));
        }
        finally
        {
            Release();
        }
    }

    // Pulsed when busy goes back to 0, for callbacks waiting their turn.
    private readonly object idle = new();

    /// <summary>As <see cref="Exclusively"/>, but waits for whatever is running to finish instead of refusing.</summary>
    private void WhenIdle(Action action)
    {
        lock (idle)
        {
            Interlocked.Increment(ref waiting);
            try
            {
                while (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
                    Monitor.Wait(idle, 50);
            }
            finally
            {
                Interlocked.Decrement(ref waiting);
            }
        }

        try
        {
            RunHere(InNumberMode(action));
        }
        finally
        {
            Release();
        }
    }

    // How many callbacks wait in WhenIdle, so Release only takes the lock to wake one.
    private int waiting;

    private void Release()
    {
        // Both are full fences: a waiter counts itself before it tries busy, and this frees busy
        // before it reads the count, so either the waiter sees it free or this sees the waiter.
        Interlocked.Exchange(ref busy, 0);
        if (Volatile.Read(ref waiting) > 0)
        {
            lock (idle)
                Monitor.PulseAll(idle);
        }
    }

    /// <summary>As <see cref="Exclusively"/>, but completes a task instead of blocking the caller.</summary>
    private Task ExclusivelyAsync(Action action)
    {
        if (Interlocked.Exchange(ref busy, 1) == 1)
            throw new InvalidOperationException(
                "This SmoltLang is already running a script; use one per script that runs at the same time."
            );

        action = InNumberMode(action);

        if (runInPlace)
        {
            try
            {
                action();
                return Task.CompletedTask;
            }
            catch (Exception e)
            {
                return Task.FromException(e);
            }
            finally
            {
                Release();
            }
        }

        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? failure = null;
        try
        {
            StartScriptThread(
                () =>
                {
                    try
                    {
                        action();
                    }
                    catch (Exception e)
                    {
                        failure = e;
                    }
                },
                () =>
                {
                    // Free before completing, so what awaits this can start the next thing straight
                    // away, on the same thread: by now it is waiting for work again.
                    Release();
                    if (failure == null)
                        done.SetResult();
                    else
                        done.SetException(failure);
                }
            );
        }
        catch
        {
            Release();
            throw;
        }

        return done.Task;
    }

    // Deep Smolt recursion needs a deep native stack, so work runs on one of the shared
    // large-stack threads, which are kept for the next run rather than started each time.
    private static void StartScriptThread(Action action, Action then) =>
        ScriptThreads.Start(action, then);

    // In a browser there is only the one thread, so the static work (analysis, compiling) runs in place.
    private static void RunWithLargeStack(Action action)
    {
        if (OperatingSystem.IsBrowser())
            action();
        else
            ScriptThreads.Run(action);
    }

    /// <summary>
    /// The action with this SmoltLang's <see cref="Numbers"/> in force on the thread that runs it,
    /// and whatever was there before put back after, so it doesn't reach another SmoltLang
    /// running on that thread, before, after or around it.
    /// </summary>
    private Action InNumberMode(Action action)
    {
        bool doubles = interpreter.DoublesOnly;
        return () =>
        {
            bool before = SmoltObject.DoublesOnly;
            SmoltObject.DoublesOnly = doubles;
            try
            {
                action();
            }
            finally
            {
                SmoltObject.DoublesOnly = before;
            }
        };
    }

    private void RunHere(Action action)
    {
        if (runInPlace)
            action();
        else
            ScriptThreads.Run(action);
    }

    internal sealed class DiagnosticCollector : IReporter
    {
        public List<Diagnostic> Diagnostics { get; } = [];

        public void Report(Diagnostic diagnostic) => Diagnostics.Add(diagnostic);
    }
}
