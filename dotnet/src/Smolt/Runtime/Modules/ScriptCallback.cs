using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Smolt.Runtime;

/// <summary>
/// A Smolt function standing in for a .NET delegate, such as a Func&lt;Order, bool&gt; parameter or
/// an event handler. It runs on the script's interpreter: straight away when the delegate is
/// called on the thread running the script (a .NET method calling it back), and otherwise once
/// the interpreter is free, as a call from the host would, so the script never runs on two
/// threads at once.
/// </summary>
public sealed class ScriptCallback
{
    private static readonly ConcurrentDictionary<Type, Func<ScriptCallback, Delegate>> Factories =
        new();

    private readonly Interpreter interpreter;
    private readonly SmoltObject function;
    private readonly Type returns;
    private readonly bool senderLast;
    private readonly string? eventName;

    // Set when the subscription that made this callback is removed, so a raise already under way
    // (the event source copied its handlers before the removal) doesn't run the function.
    private volatile bool detached;

    /// <param name="senderLast">For an event handler (object sender, T e): pass e first, so a handler can take only e.</param>
    /// <param name="eventName">The .NET name of the event this handles, when on made it.</param>
    private ScriptCallback(
        Interpreter interpreter,
        SmoltObject function,
        Type returns,
        bool senderLast,
        string? eventName
    )
    {
        this.interpreter = interpreter;
        this.function = function;
        this.returns = returns;
        this.senderLast = senderLast;
        this.eventName = eventName;
    }

    /// <summary>A delegate of the type that calls a Smolt function.</summary>
    internal static Delegate For(
        Type delegateType,
        Interpreter interpreter,
        SmoltObject function
    ) => For(delegateType, interpreter, function, false, null, out _);

    /// <summary>As <see cref="For(Type, Interpreter, SmoltObject)"/>, giving the callback behind the delegate too.</summary>
    internal static Delegate For(
        Type delegateType,
        Interpreter interpreter,
        SmoltObject function,
        bool senderLast,
        string? eventName,
        out ScriptCallback callback
    )
    {
        Type returns = delegateType.GetMethod("Invoke")!.ReturnType;
        callback = new ScriptCallback(interpreter, function, returns, senderLast, eventName);
        return Factories.GetOrAdd(delegateType, Factory)(callback);
    }

    /// <summary>Stops the function running when the delegate is called from now on.</summary>
    internal void Detach() => detached = true;

    /// <summary>Whether a parameter of the type can take a Smolt function: a delegate type other than Delegate itself.</summary>
    internal static bool IsDelegate(Type type) =>
        typeof(Delegate).IsAssignableFrom(type)
        && type != typeof(Delegate)
        && type != typeof(MulticastDelegate);

    /// <summary>
    /// Whether a delegate type has the event handler shape, (object sender, T e) returning nothing.
    /// </summary>
    internal static bool IsHandlerShaped(Type delegateType) =>
        delegateType.GetMethod("Invoke") is { ReturnType: var result } invoke
        && result == typeof(void)
        && invoke.GetParameters() is [{ ParameterType: var sender }, _]
        && sender == typeof(object);

    /// <summary>Called by the delegate with its arguments; returns the function's result converted to the delegate's.</summary>
    public object? Invoke(object?[] arguments)
    {
        if (detached)
            return returns == typeof(void) || !returns.IsValueType
                ? null
                : Activator.CreateInstance(returns);

        if (senderLast && arguments.Length == 2)
            arguments = [arguments[1], arguments[0]];

        ISmoltCallable callable = function.AsCallable()!;
        int count =
            callable.Arity != ISmoltCallable.Variadic && callable.Arity < arguments.Length
                ? callable.Arity
                : arguments.Length;
        SmoltObject[] values;
        try
        {
            using (Interop.ConvertingFor(interpreter))
                values = arguments.Take(count).Select(Interop.FromClr).ToArray();
        }
        catch (RuntimeError error) when (!interpreter.IsRunningOnCurrentThread)
        {
            // Raised from outside the script, an argument the script may not have (a reflection
            // object) fails as the handler itself would.
            ScriptException failure = new([
                new Diagnostic(DiagnosticKind.Runtime, 0, 0, 0, error.Message),
            ]);
            if (
                returns == typeof(void)
                && interpreter.ReportHandlerFailure?.Invoke(failure, eventName) == true
            )
                return null;
            throw failure;
        }

        if (interpreter.IsRunningOnCurrentThread)
        {
            SmoltObject inline = interpreter.CallInline(callable, values);
            return returns == typeof(void)
                ? null
                : Interop.Item(inline, returns, "function's result");
        }

        Func<SmoltObject, SmoltObject[], SmoltObject> callWhenIdle = interpreter.CallWhenIdle
            ?? throw new InvalidOperationException(
                "This script function can only be called while its script runs."
            );
        if (returns != typeof(void))
            return Interop.To(
                callWhenIdle(function, values),
                returns,
                "What the function returned"
            );

        // A handler gives nothing back, so the host may take its failure instead of the code that
        // raised the event (SmoltLang.HandlerFailed); a function with a result always throws.
        try
        {
            callWhenIdle(function, values);
        }
        catch (ScriptException failure)
        {
            if (interpreter.ReportHandlerFailure?.Invoke(failure, eventName) != true)
                throw;
        }

        return null;
    }

    private static Func<ScriptCallback, Delegate> Factory(Type delegateType)
    {
        MethodInfo invoke = delegateType.GetMethod("Invoke")!;
        ParameterInfo[] parameters = invoke.GetParameters();
        if (parameters.Any(p => p.ParameterType.IsByRef || p.ParameterType.IsPointer))
            throw new RuntimeError(
                $"A script function can't stand in for a {delegateType.Name}, which has ref or out parameters."
            );

        ParameterExpression callback = Expression.Parameter(typeof(ScriptCallback), "callback");
        ParameterExpression[] arguments = parameters
            .Select(p => Expression.Parameter(p.ParameterType, p.Name))
            .ToArray();
        Expression call = Expression.Call(
            callback,
            typeof(ScriptCallback).GetMethod(nameof(Invoke))!,
            Expression.NewArrayInit(
                typeof(object),
                arguments.Select(a => Expression.Convert(a, typeof(object)))
            )
        );
        Expression body =
            invoke.ReturnType == typeof(void) ? call : Expression.Convert(call, invoke.ReturnType);

        LambdaExpression handler = Expression.Lambda(delegateType, body, arguments);
        return Expression.Lambda<Func<ScriptCallback, Delegate>>(handler, callback).Compile();
    }
}

/// <summary>
/// on(event, handler) and off(event, handler) for .NET objects with events. Each interpreter keeps
/// the subscriptions its scripts made (<see cref="ScriptSubscriptions"/>), so off can find the
/// delegate that on made for a handler, and the host can remove them all.
/// </summary>
internal static class ScriptEvents
{
    /// <summary>The on and off methods for a type with public instance events; none if it has none.</summary>
    public static IEnumerable<NativeMethod> MethodsFor(Type type, ISet<string> taken)
    {
        EventInfo[] events = type.GetEvents(BindingFlags.Public | BindingFlags.Instance);
        if (events.Length == 0)
            yield break;

        string names = string.Join(
            ", ",
            events.Select(e => "\"" + NativeModules.CamelCase(e.Name) + "\"")
        );
        if (!taken.Contains("on"))
        {
            yield return new NativeMethod(
                "on",
                $"Calls handler(e) each time the event happens, with the event's arguments. Events: {names}.",
                ResultKind.Nil,
                (interpreter, self, a) => On(interpreter, self, a[0], a[1]),
                "on(event, handler)"
            );
        }

        if (!taken.Contains("off"))
        {
            yield return new NativeMethod(
                "off",
                "Stops calling a handler that on gave the event. Returns true if it was there.",
                ResultKind.Bool,
                (interpreter, self, a) =>
                    SmoltObject.FromBool(
                        interpreter.Subscriptions.Remove(
                            self.AsNative()!.Value,
                            Find(self, a[0]),
                            a[1]
                        )
                    ),
                "off(event, handler)"
            );
        }
    }

    private static SmoltObject On(
        Interpreter interpreter,
        SmoltObject self,
        SmoltObject name,
        SmoltObject handler
    )
    {
        EventInfo info = Find(self, name);
        if (handler.AsCallable() == null)
            throw new RuntimeError(
                $"on expects a function for the handler but got {handler.Described}."
            )
            {
                Kind = ErrorKinds.Type,
            };

        interpreter.Subscriptions.Add(self.AsNative()!.Value, info, handler, interpreter);
        return SmoltObject.Nil;
    }

    private static EventInfo Find(SmoltObject self, SmoltObject name)
    {
        object target = self.AsNative()!.Value;
        string text = name.AsString()
            ?? throw new RuntimeError(
                $"Expected the event's name as a string but got {name.Described}."
            )
            {
                Kind = ErrorKinds.Type,
            };
        EventInfo[] events = target
            .GetType()
            .GetEvents(BindingFlags.Public | BindingFlags.Instance);
        return events.FirstOrDefault(e =>
            string.Equals(e.Name, text, StringComparison.OrdinalIgnoreCase)
        )
            ?? throw new RuntimeError(
                $"{target.GetType().Name} has no event '{text}'; it has {string.Join(", ", events.Select(e => NativeModules.CamelCase(e.Name)))}."
            );
    }
}

/// <summary>
/// The event subscriptions one interpreter's scripts made with on, by the object whose event it
/// is (held weakly, so a subscription doesn't keep a short-lived object alive). Safe to use from
/// any thread: the script adds and removes on its own thread while the host may remove them all
/// from another, and an event may be raised on any thread meanwhile.
/// </summary>
internal sealed class ScriptSubscriptions
{
    private sealed record Subscription(
        EventInfo Event,
        SmoltObject Handler,
        Delegate Delegate,
        ScriptCallback Callback,
        long Number
    );

    // Numbers the subscriptions in the order they were made, so a snapshot can tell which came after it.
    private long made;

    private readonly ConditionalWeakTable<object, List<Subscription>> byTarget = new();

    // Held while the event itself is changed too, so a subscription is never added to the event
    // without being recorded, or recorded after RemoveAll has run.
    private readonly Lock gate = new();

    /// <summary>Makes a delegate calling the handler, adds it to the event and records it.</summary>
    public void Add(object target, EventInfo info, SmoltObject handler, Interpreter interpreter)
    {
        Type type = info.EventHandlerType!;
        Delegate handlerDelegate = ScriptCallback.For(
            type,
            interpreter,
            handler,
            ScriptCallback.IsHandlerShaped(type),
            info.Name,
            out ScriptCallback callback
        );
        lock (gate)
        {
            info.AddEventHandler(target, handlerDelegate);
            byTarget
                .GetOrCreateValue(target)
                .Add(new Subscription(info, handler, handlerDelegate, callback, ++made));
        }
    }

    /// <summary>Removes the subscription on made for this handler of the event; false if there was none.</summary>
    public bool Remove(object target, EventInfo info, SmoltObject handler)
    {
        lock (gate)
        {
            if (!byTarget.TryGetValue(target, out List<Subscription>? list))
                return false;

            Subscription? found = list.FirstOrDefault(s => s.Event == info && s.Handler == handler);
            if (found == null)
                return false;

            list.Remove(found);
            Unsubscribe(target, found);
            return true;
        }
    }

    /// <summary>Removes every subscription, returning how many there were.</summary>
    public int RemoveAll() => RemoveAfter(0);

    /// <summary>A mark for <see cref="RemoveAfter"/>, and how many subscriptions made up to it are still in place.</summary>
    public (long Mark, int Kept) Mark()
    {
        lock (gate)
            return (made, Counted(made));
    }

    /// <summary>How many subscriptions made up to the mark are still in place.</summary>
    public int CountUpTo(long mark)
    {
        lock (gate)
            return Counted(mark);
    }

    private int Counted(long mark) =>
        ((IEnumerable<KeyValuePair<object, List<Subscription>>>)byTarget).Sum(entry =>
            entry.Value.Count(s => s.Number <= mark)
        );

    /// <summary>Removes the subscriptions made after the mark (all of them after 0), returning how many there were.</summary>
    public int RemoveAfter(long mark)
    {
        lock (gate)
        {
            int count = 0;
            foreach (
                (object target, List<Subscription> list) in (IEnumerable<
                    KeyValuePair<object, List<Subscription>>
                >)
                    byTarget
            )
            {
                foreach (Subscription subscription in list.Where(s => s.Number > mark))
                {
                    Unsubscribe(target, subscription);
                    count++;
                }

                list.RemoveAll(s => s.Number > mark);
            }

            return count;
        }
    }

    private static void Unsubscribe(object target, Subscription subscription)
    {
        subscription.Callback.Detach();
        subscription.Event.RemoveEventHandler(target, subscription.Delegate);
    }
}
