using System.Reflection;
using Smolt.Modules;
using Smolt.Parser;
using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt;

/// <summary>What a host application gives its scripts: values, functions and modules of its own.</summary>
public sealed partial class SmoltLang
{
    /// <summary>
    /// Defines a global every file of the script sees, from any .NET value: a number, string, bool,
    /// enum value, list or dictionary (a writable IList&lt;T&gt; or IDictionary&lt;string, T&gt; is used in
    /// place, so the script's changes reach it; others are copied), a delegate (a function whose parameters convert as a module function's
    /// do), or any other object, whose public properties and methods the script uses in camelCase.
    /// Host globals are built-ins: they stay through <see cref="Reset"/>, and help() lists them.
    /// </summary>
    /// <param name="documentation">What help() and the editor say about it.</param>
    public void SetGlobal(string name, object? value, string? documentation = null)
    {
        CheckName(name);
        interpreter.AddNative(
            value is Delegate function
                ? Builtin.For(NativeModules.FunctionOf(name, function, documentation))
                : new Builtin(name, name, documentation ?? "", HostValue(value, nameof(value)))
        );
    }

    /// <summary>A host's value as a script's, refusing one that would reach reflection.</summary>
    private SmoltObject HostValue(object? value, string parameter)
    {
        using Interop.ReflectionScope _ = Interop.ConvertingFor(interpreter);
        try
        {
            return InNumberMode(() => Interop.FromClr(value));
        }
        catch (RuntimeError error) when (error.Kind == ErrorKinds.Refused)
        {
            throw new ArgumentException(error.Message, parameter, error);
        }
    }

    /// <summary>The conversion done with this SmoltLang's <see cref="Numbers"/> in force, as scripts see them.</summary>
    private T InNumberMode<T>(Func<T> convert)
    {
        bool before = SmoltObject.DoublesOnly;
        SmoltObject.DoublesOnly = interpreter.DoublesOnly;
        try
        {
            return convert();
        }
        finally
        {
            SmoltObject.DoublesOnly = before;
        }
    }

    /// <summary>Refuses a type or object that would give scripts reflection, unless they may import .NET namespaces.</summary>
    private void CheckNotReflection(Type type, string parameter)
    {
        if (Interop.ReflectionName(type) is { } name && Imports != ImportPolicy.DotNet)
            throw new ArgumentException(Interop.ReflectionRefusal(name), parameter);
    }

    /// <summary>Converts the host's arguments to a call into the script.</summary>
    private SmoltObject[] HostArguments(object?[] arguments)
    {
        using Interop.ReflectionScope _ = Interop.ConvertingFor(interpreter);
        return InNumberMode(() => arguments.Select(Interop.FromClr).ToArray());
    }

    /// <summary>
    /// Adds a module written as a class marked [SmoltModule]: its public static methods are the
    /// module's functions and its public static properties and fields its values.
    /// </summary>
    public void AddModule(Type moduleType)
    {
        if (!NativeModules.IsModule(moduleType))
            throw new ArgumentException(
                $"{moduleType.FullName} has no [SmoltModule] attribute.",
                nameof(moduleType)
            );

        CheckName(NativeModules.ModuleName(moduleType));
        interpreter.AddNative(Builtin.For(NativeModules.TypeOfModule(moduleType)));
    }

    /// <summary>
    /// Adds a module made from an object: its public instance methods are the module's functions
    /// and its public properties its values, so each script can be given its own state.
    /// </summary>
    /// <param name="name">The name scripts use; the class's [SmoltModule] name when null.</param>
    public void AddModule(object module, string? name = null)
    {
        Type type = module.GetType();
        CheckNotReflection(type, nameof(module));
        name ??= type.GetCustomAttribute<SmoltModuleAttribute>()?.Name
            ?? throw new ArgumentException(
                $"Give a name for the module, or mark {type.Name} with [SmoltModule].",
                nameof(name)
            );

        CheckName(name);
        interpreter.AddNative(
            Builtin.ForInstance(NativeModules.TypeOfModuleInstance(type, name), module)
        );
    }

    /// <summary>
    /// Lets scripts use a .NET type by its name: calling it calls a public constructor, picked by
    /// the arguments (Discount(10, "SUMMER")); its public static members are read through it
    /// (Discount.none); and 'value is Discount' and the match pattern 'Discount d' test for it.
    /// </summary>
    public void AddType<T>(string? name = null) => AddType(typeof(T), name);

    /// <inheritdoc cref="AddType{T}(string?)"/>
    /// <param name="type">The type.</param>
    /// <param name="name">The name scripts use; the type's own name when null.</param>
    public void AddType(Type type, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type.IsGenericTypeDefinition || type.IsPointer || type.IsByRef)
            throw new ArgumentException(
                $"{type.Name} can't be used by scripts: give a type with no open type parameters.",
                nameof(type)
            );

        CheckNotReflection(type, nameof(type));
        name ??= type.IsGenericType
            ? throw new ArgumentException(
                $"Give a name for the generic type {type.Name}.",
                nameof(name)
            )
            : type.Name;
        CheckName(name);
        interpreter.AddNative(Builtin.ForType(new HostType(type, name)));
    }

    /// <summary>
    /// Gives scripts a script of the host's by name, such as shared rules kept in a database:
    /// <c>import "common/tax" as tax</c> (".smolt" may be left out) finds it before looking on
    /// disk, from any file, and outside any folder <see cref="Locator"/> confines imports to.
    /// Adding one of a name again replaces it; a run imports the text it finds then. Tooling from
    /// <see cref="LanguageServiceFor"/> sees them too.
    /// </summary>
    public void AddScript(string name, string source) => interpreter.Scripts.Add(name, source);

    /// <summary>
    /// Keeps only the named standard built-ins, such as <see cref="Runtime.Builtins.Safe"/>; what the host
    /// added stays. A script that uses one left out is told it isn't available.
    /// </summary>
    public void UseBuiltins(IEnumerable<string> names) => interpreter.UseBuiltins(names);

    /// <summary>The built-ins this host's scripts can use: the standard ones it kept and those it added.</summary>
    public IReadOnlyList<Builtin> Builtins => [.. interpreter.Natives];

    /// <summary>
    /// Editor tooling for a script this host will run: completion, hover, signature help and
    /// Problems know the host's own globals and modules, and not the built-ins it left out.
    /// </summary>
    /// <param name="filePath">Where the script is saved, so imports can be found; null if it isn't.</param>
    /// <param name="imports">
    /// Shared analyses of imported files; when null, a new set that sees the host's built-ins,
    /// finds imports with <see cref="Locator"/> and reads them through <see cref="Sources"/>.
    /// </param>
    public LanguageService LanguageServiceFor(
        string source,
        string? filePath = null,
        ImportedFiles? imports = null
    )
    {
        IReadOnlyList<Builtin> natives = Builtins;
        return new LanguageService(
            source,
            Analyze(source),
            filePath,
            imports
                ?? new ImportedFiles(Sources, Locator, natives)
                {
                    Policy = Imports,
                    Scripts = interpreter.Scripts,
                },
            natives
        );
    }

    /// <summary>
    /// Describes what this host gives its scripts, as JSON for a <c>smolt-host.json</c> file beside
    /// them (<see cref="HostDescription.FileName"/>): the globals, modules and types it added, with
    /// their members, the types those return and their documentation, the standard built-ins it
    /// withheld and its <see cref="Imports"/> policy. The language server reads the nearest such
    /// file, so an editor offers the host's names without running the host.
    /// </summary>
    public string DescribeHost() => HostDescription.Write(Builtins, Imports);

    /// <summary>What scripts may import: scripts and assemblies (the default), scripts only, or nothing.</summary>
    public ImportPolicy Imports
    {
        get => interpreter.Imports;
        set => interpreter.Imports = value;
    }

    /// <summary>
    /// Whether a function checks its hinted parameters as it is entered, so <c>discount("x")</c>
    /// for <c>fun discount(order: Order)</c> stops with "discount(order: Order) was given a string."
    /// On by default; nil fits every hint, and parameters without hints are never checked.
    /// </summary>
    public bool CheckHints
    {
        get => interpreter.CheckHints;
        set => interpreter.CheckHints = value;
    }

    /// <summary>
    /// The longest a run, call or evaluation may take before it stops with "The script took longer
    /// than 2 seconds."; no limit when null. Module functions are asked to stop too.
    /// </summary>
    public TimeSpan? Timeout
    {
        get => interpreter.Timeout;
        set => interpreter.Timeout = value;
    }

    /// <summary>
    /// How scripts work out numbers: <see cref="NumberMode.Exact"/> (the default) as exact
    /// decimals, or <see cref="NumberMode.Double"/> as IEEE doubles, as JavaScript does.
    /// </summary>
    /// <exception cref="InvalidOperationException">Set while a run, call or evaluation is in progress.</exception>
    public NumberMode Numbers
    {
        get => interpreter.DoublesOnly ? NumberMode.Double : NumberMode.Exact;
        set
        {
            if (Volatile.Read(ref busy) != 0)
                throw new InvalidOperationException(
                    "This SmoltLang is running a script; set Numbers before it runs."
                );
            interpreter.DoublesOnly = value == NumberMode.Double;
        }
    }

    /// <summary>For tests: whether timers fire during a run, which in a browser they don't.</summary>
    internal bool TimersFire
    {
        get => interpreter.TimersFire;
        set => interpreter.TimersFire = value;
    }

    /// <summary>
    /// The most loop passes and function calls a run, call or evaluation may make, which stops a
    /// runaway loop however fast the machine is; no limit when null.
    /// </summary>
    public long? MaxSteps
    {
        get => interpreter.MaxSteps;
        set => interpreter.MaxSteps = value;
    }

    /// <summary>The most characters print and modules may write in a run, call or evaluation; no limit when null.</summary>
    public long? MaxOutput
    {
        get => interpreter.MaxOutput;
        set => interpreter.MaxOutput = value;
    }

    /// <summary>
    /// The most bytes a run, call or evaluation may allocate before it stops with "The script used
    /// more than 50 MB."; no limit when null. This counts allocation on the script's thread, not
    /// memory still in use: a script that makes and drops a large value many times can reach it.
    /// Natives that build a large value in one go (range, repeat, padStart, join, list +, spread,
    /// File.read) check first and stop before allocating it.
    /// </summary>
    public long? MaxMemory
    {
        get => interpreter.MaxMemory;
        set => interpreter.MaxMemory = value;
    }

    /// <summary>A global's value as a .NET value, as a module function would receive it as object.</summary>
    /// <exception cref="ScriptException">The script has no such global.</exception>
    public object? GetGlobal(string name) => Interop.ToObject(Global(name));

    /// <summary>A global's value converted to a .NET type: a number type, string, bool, IList&lt;object?&gt;, IDictionary&lt;string, object?&gt;, an object the host gave, or object.</summary>
    /// <exception cref="InvalidCastException">The value isn't of that type.</exception>
    public T GetGlobal<T>(string name) =>
        (T)Interop.To(Global(name), typeof(T), $"'{name}'", interpreter)!;

    /// <summary>Whether the script has a global of that name, such as a function the host may call.</summary>
    public bool HasGlobal(string name) => interpreter.Globals.TryGet(name, out _);

    /// <summary>Calls a function the script defined, such as an event handler, with .NET values as its arguments.</summary>
    /// <exception cref="ScriptException">The script has no such function, or it failed.</exception>
    public object? Call(string function, params object?[] arguments) =>
        Interop.ToObject(CallValue(Global(function), function, arguments));

    /// <summary>Calls a function the script gave the host, as a module function or delegate receives it.</summary>
    public object? Call(ScriptValue function, params object?[] arguments) =>
        Interop.ToObject(CallValue(Interop.FromClr(function), "function", arguments));

    /// <summary>Calls a function the script defined and converts its result, as <see cref="GetGlobal{T}"/> does.</summary>
    public T Call<T>(string function, params object?[] arguments) =>
        (T)
            Interop.To(
                CallValue(Global(function), function, arguments),
                typeof(T),
                $"What {function} returned",
                interpreter
            )!;

    /// <summary>
    /// Runs Smolt source in the script's globals, as left by the last run, and returns the value of
    /// its last statement if that is an expression: Evaluate("order.total > 100").
    /// </summary>
    /// <exception cref="ScriptException">The source has a mistake or failed.</exception>
    public object? Evaluate(string source) => Interop.ToObject(EvaluateValue(source));

    /// <summary>Evaluates source and converts its value, as <see cref="GetGlobal{T}"/> does.</summary>
    public T Evaluate<T>(string source) =>
        (T)Interop.To(EvaluateValue(source), typeof(T), "The value", interpreter)!;

    /// <summary>As <see cref="Call(string, object?[])"/>, on the script's thread without blocking the caller.</summary>
    public async Task<object?> CallAsync(string function, params object?[] arguments) =>
        Interop.ToObject(
            await CallValueAsync(Global(function), function, arguments, CancellationToken.None)
        );

    /// <summary>As <see cref="Call(string, object?[])"/>, without blocking, stopping if the token is cancelled.</summary>
    public async Task<object?> CallAsync(
        string function,
        CancellationToken cancellationToken,
        params object?[] arguments
    ) =>
        Interop.ToObject(
            await CallValueAsync(Global(function), function, arguments, cancellationToken)
        );

    /// <summary>As <see cref="Call{T}(string, object?[])"/>, without blocking the caller.</summary>
    public Task<T> CallAsync<T>(string function, params object?[] arguments) =>
        CallAsync<T>(function, CancellationToken.None, arguments);

    /// <summary>As <see cref="Call{T}(string, object?[])"/>, without blocking, stopping if the token is cancelled.</summary>
    public async Task<T> CallAsync<T>(
        string function,
        CancellationToken cancellationToken,
        params object?[] arguments
    ) =>
        (T)
            Interop.To(
                await CallValueAsync(Global(function), function, arguments, cancellationToken),
                typeof(T),
                $"What {function} returned",
                interpreter
            )!;

    /// <summary>Calls a function the script gave the host and converts its result, as <see cref="GetGlobal{T}"/> does.</summary>
    public T Call<T>(ScriptValue function, params object?[] arguments) =>
        (T)
            Interop.To(
                CallValue(Interop.FromClr(function), "function", arguments),
                typeof(T),
                "What the function returned",
                interpreter
            )!;

    /// <summary>As <see cref="Call(ScriptValue, object?[])"/>, without blocking the caller.</summary>
    public Task<object?> CallAsync(ScriptValue function, params object?[] arguments) =>
        CallAsync(function, CancellationToken.None, arguments);

    /// <summary>As <see cref="Call(ScriptValue, object?[])"/>, without blocking, stopping if the token is cancelled.</summary>
    public async Task<object?> CallAsync(
        ScriptValue function,
        CancellationToken cancellationToken,
        params object?[] arguments
    ) =>
        Interop.ToObject(
            await CallValueAsync(
                Interop.FromClr(function),
                "function",
                arguments,
                cancellationToken
            )
        );

    /// <summary>As <see cref="Call{T}(ScriptValue, object?[])"/>, without blocking the caller.</summary>
    public Task<T> CallAsync<T>(ScriptValue function, params object?[] arguments) =>
        CallAsync<T>(function, CancellationToken.None, arguments);

    /// <summary>As <see cref="Call{T}(ScriptValue, object?[])"/>, without blocking, stopping if the token is cancelled.</summary>
    public async Task<T> CallAsync<T>(
        ScriptValue function,
        CancellationToken cancellationToken,
        params object?[] arguments
    ) =>
        (T)
            Interop.To(
                await CallValueAsync(
                    Interop.FromClr(function),
                    "function",
                    arguments,
                    cancellationToken
                ),
                typeof(T),
                "What the function returned",
                interpreter
            )!;

    /// <summary>As <see cref="Evaluate(string)"/>, without blocking the caller.</summary>
    public async Task<object?> EvaluateAsync(
        string source,
        CancellationToken cancellationToken = default
    ) => Interop.ToObject(await EvaluateValueAsync(source, cancellationToken));

    /// <summary>As <see cref="Evaluate{T}"/>, without blocking the caller.</summary>
    public async Task<T> EvaluateAsync<T>(
        string source,
        CancellationToken cancellationToken = default
    ) =>
        (T)
            Interop.To(
                await EvaluateValueAsync(source, cancellationToken),
                typeof(T),
                "The value",
                interpreter
            )!;

    private async Task<SmoltObject> CallValueAsync(
        SmoltObject function,
        string name,
        object?[] arguments,
        CancellationToken cancellationToken
    )
    {
        CheckCallable(function, name);
        SmoltObject result = SmoltObject.Nil;
        await HostRunAsync(
            cancellation =>
                result = interpreter.Call(function, HostArguments(arguments), Output, cancellation),
            cancellationToken
        );
        return result;
    }

    private async Task<SmoltObject> EvaluateValueAsync(
        string source,
        CancellationToken cancellationToken
    )
    {
        SmoltObject result = SmoltObject.Nil;
        await HostRunAsync(
            cancellation => result = EvaluateOnScriptThread(source, cancellation),
            cancellationToken
        );
        return result;
    }

    private SmoltObject Global(string name) =>
        interpreter.Globals.TryGet(name, out SmoltObject value)
            ? value
            : throw Failure(
                new Diagnostic(
                    DiagnosticKind.Runtime,
                    0,
                    0,
                    0,
                    $"The script has no global named '{name}'."
                )
            );

    private void CheckCallable(SmoltObject function, string name)
    {
        if (function.AsCallable() == null)
            throw Failure(
                new Diagnostic(
                    DiagnosticKind.Runtime,
                    0,
                    0,
                    0,
                    $"'{name}' is {function.Described}, not a function."
                )
            );
    }

    private SmoltObject CallValue(SmoltObject function, string name, object?[] arguments)
    {
        CheckCallable(function, name);
        SmoltObject result = SmoltObject.Nil;
        HostRun(cancellation =>
            result = interpreter.Call(function, HostArguments(arguments), Output, cancellation)
        );
        return result;
    }

    /// <summary>
    /// For a delegate or event handler made from a script function and called on a thread the
    /// script isn't running on: waits until this SmoltLang is free, then calls the function.
    /// </summary>
    private SmoltObject CallWhenIdle(SmoltObject function, SmoltObject[] arguments)
    {
        SmoltObject result = SmoltObject.Nil;
        WhenIdle(() =>
            HostWork(
                cancellation =>
                    result = interpreter.Call(function, arguments, Output, cancellation),
                CancellationToken.None
            )
        );
        return result;
    }

    /// <summary>
    /// Removes every event handler this SmoltLang's scripts added with <c>on</c> and haven't
    /// removed with <c>off</c>, as before replacing the script that added them; <see cref="Reset"/>
    /// does this too. Safe to call from any thread, while the script runs or not. A handler
    /// already called on another thread when this runs doesn't run. Returns how many it removed.
    /// </summary>
    public int Unsubscribe() => interpreter.Subscriptions.RemoveAll();

    /// <summary>
    /// Raised when a script function handling an event (or standing in for any delegate that
    /// returns nothing) fails or hits a limit while called from outside the script's run, such as
    /// an event the host raises. With a handler here, the failure comes here instead of being
    /// thrown as a <see cref="ScriptException"/> into the code that raised the event, so that
    /// code, and the event's other handlers, carry on. Raised on the thread that called the
    /// delegate, once this SmoltLang is free again, so a handler may call into it. A function
    /// that returns a value, or one called while the script runs, still throws: there is no
    /// result to give, or the failure is the script's own.
    /// </summary>
    public event EventHandler<HandlerFailedEventArgs>? HandlerFailed;

    private bool ReportHandlerFailure(ScriptException error, string? eventName)
    {
        EventHandler<HandlerFailedEventArgs>? handlers = HandlerFailed;
        if (handlers == null)
            return false;

        handlers(this, new HandlerFailedEventArgs(error, eventName));
        return true;
    }

    private SmoltObject EvaluateValue(string source)
    {
        SmoltObject result = SmoltObject.Nil;
        HostRun(cancellation => result = EvaluateOnScriptThread(source, cancellation));
        return result;
    }

    private SmoltObject EvaluateOnScriptThread(string source, CancellationToken cancellation)
    {
        SmoltScript script = CompileOnCurrentThread(source);
        if (script.HasErrors)
            throw Failure(script.Diagnostics.Where(d => !d.IsWarning).ToArray());

        return interpreter.Evaluate(script, Output, cancellation);
    }

    /// <summary>Runs work for the host on the script thread, turning a script error into a ScriptException.</summary>
    private void HostRun(Action<CancellationToken> work)
    {
        diagnostics.Clear();
        Exclusively(() => HostWork(work, CancellationToken.None));
    }

    private Task HostRunAsync(Action<CancellationToken> work, CancellationToken cancellationToken)
    {
        diagnostics.Clear();
        return ExclusivelyAsync(() => HostWork(work, cancellationToken));
    }

    private void HostWork(Action<CancellationToken> work, CancellationToken cancellationToken)
    {
        try
        {
            interpreter.Input = Input;
            interpreter.BaseDirectory = BaseDirectory;
            work(cancellationToken);
        }
        catch (RuntimeError error)
        {
            throw Failure(DiagnosticsOf(error).ToArray());
        }
        finally
        {
            Output.Flush();
        }
    }

    private ScriptException Failure(params Diagnostic[] found)
    {
        diagnostics.Clear();
        diagnostics.AddRange(found);
        return new ScriptException(found);
    }

    private static void CheckName(string name)
    {
        bool valid =
            name.Length > 0
            && (char.IsLetter(name[0]) || name[0] == '_')
            && name.All(c => char.IsLetterOrDigit(c) || c == '_');
        if (!valid || Scanner.Keywords.Contains(name))
            throw new ArgumentException(
                $"'{name}' can't be used as a name in a script.",
                nameof(name)
            );
    }
}

/// <summary>A script's event handler failed: see <see cref="SmoltLang.HandlerFailed"/>.</summary>
public sealed class HandlerFailedEventArgs(ScriptException error, string? eventName) : EventArgs
{
    /// <summary>What went wrong, as a host's Call would have thrown it.</summary>
    public ScriptException Error { get; } = error;

    /// <summary>The .NET name of the event the handler was given with <c>on</c>, such as "OrderPlaced"; null for any other delegate.</summary>
    public string? EventName { get; } = eventName;
}

/// <summary>A script failed, or had a mistake, when the host called into it.</summary>
public sealed class ScriptException(IReadOnlyList<Diagnostic> diagnostics)
    : Exception(string.Join("\n", diagnostics.Select(d => d.ToString())))
{
    /// <summary>What went wrong, with lines where they are known.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; } = diagnostics;

    /// <summary>
    /// For a runtime error, the script's calls in progress when it happened, innermost first
    /// (<see cref="Diagnostic.StackTrace"/>); empty for a mistake found before running.
    /// </summary>
    public IReadOnlyList<ScriptStackFrame> ScriptStackTrace =>
        Diagnostics.LastOrDefault(d => d.Kind == DiagnosticKind.Runtime)?.StackTrace ?? [];
}
