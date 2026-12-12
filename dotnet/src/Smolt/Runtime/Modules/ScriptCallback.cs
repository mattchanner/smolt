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
    private static readonly ConcurrentDictionary<Type, Func<ScriptCallback, Delegate>> Factories = new();

    private readonly Interpreter interpreter;
    private readonly SmoltObject function;
    private readonly Type returns;
    private readonly bool senderLast;

    /// <param name="senderLast">For an event handler (object sender, T e): pass e first, so a handler can take only e.</param>
    internal ScriptCallback(Interpreter interpreter, SmoltObject function, Type returns, bool senderLast = false)
    {
        this.interpreter = interpreter;
        this.function = function;
        this.returns = returns;
        this.senderLast = senderLast;
    }

    /// <summary>A delegate of the type that calls a Smolt function.</summary>
    internal static Delegate For(Type delegateType, Interpreter interpreter, SmoltObject function, bool senderLast = false)
    {
        Type returns = delegateType.GetMethod("Invoke")!.ReturnType;
        return Factories.GetOrAdd(delegateType, Factory)(new ScriptCallback(interpreter, function, returns, senderLast));
    }

    /// <summary>Whether a parameter of the type can take a Smolt function: a delegate type other than Delegate itself.</summary>
    internal static bool IsDelegate(Type type) =>
        typeof(Delegate).IsAssignableFrom(type) && type != typeof(Delegate) && type != typeof(MulticastDelegate);

    /// <summary>
    /// Whether a delegate type has the event handler shape, (object sender, T e) returning nothing.
    /// </summary>
    internal static bool IsHandlerShaped(Type delegateType) =>
        delegateType.GetMethod("Invoke") is { ReturnType: var result } invoke && result == typeof(void)
        && invoke.GetParameters() is [{ ParameterType: var sender }, _] && sender == typeof(object);

    /// <summary>Called by the delegate with its arguments; returns the function's result converted to the delegate's.</summary>
    public object? Invoke(object?[] arguments)
    {
        if (senderLast && arguments.Length == 2)
            arguments = [arguments[1], arguments[0]];

        ISmoltCallable callable = function.AsCallable()!;
        int count = callable.Arity != ISmoltCallable.Variadic && callable.Arity < arguments.Length ? callable.Arity : arguments.Length;
        SmoltObject[] values = arguments.Take(count).Select(Interop.FromClr).ToArray();

        if (interpreter.IsRunningOnCurrentThread)
        {
            SmoltObject inline = interpreter.CallInline(callable, values);
            return returns == typeof(void) ? null : Interop.Item(inline, returns, "function's result");
        }

        SmoltObject result = interpreter.CallWhenIdle?.Invoke(function, values)
                             ?? throw new InvalidOperationException("This script function can only be called while its script runs.");
        return returns == typeof(void) ? null : Interop.To(result, returns, "What the function returned");
    }

    private static Func<ScriptCallback, Delegate> Factory(Type delegateType)
    {
        MethodInfo invoke = delegateType.GetMethod("Invoke")!;
        ParameterInfo[] parameters = invoke.GetParameters();
        if (parameters.Any(p => p.ParameterType.IsByRef || p.ParameterType.IsPointer))
            throw new RuntimeError($"A script function can't stand in for a {delegateType.Name}, which has ref or out parameters.");

        ParameterExpression callback = Expression.Parameter(typeof(ScriptCallback), "callback");
        ParameterExpression[] arguments = parameters.Select(p => Expression.Parameter(p.ParameterType, p.Name)).ToArray();
        Expression call = Expression.Call(callback, typeof(ScriptCallback).GetMethod(nameof(Invoke))!,
            Expression.NewArrayInit(typeof(object), arguments.Select(a => Expression.Convert(a, typeof(object)))));
        Expression body = invoke.ReturnType == typeof(void) ? call : Expression.Convert(call, invoke.ReturnType);

        LambdaExpression handler = Expression.Lambda(delegateType, body, arguments);
        return Expression.Lambda<Func<ScriptCallback, Delegate>>(handler, callback).Compile();
    }
}

/// <summary>
/// on(event, handler) and off(event, handler) for .NET objects with events: subscriptions are
/// kept per object, so off can find the delegate that on made for a handler.
/// </summary>
internal static class ScriptEvents
{
    private sealed record Subscription(EventInfo Event, SmoltObject Handler, Delegate Delegate);

    private static readonly ConditionalWeakTable<object, List<Subscription>> Subscriptions = new();

    /// <summary>The on and off methods for a type with public instance events; none if it has none.</summary>
    public static IEnumerable<NativeMethod> MethodsFor(Type type, ISet<string> taken)
    {
        EventInfo[] events = type.GetEvents(BindingFlags.Public | BindingFlags.Instance);
        if (events.Length == 0)
            yield break;

        string names = string.Join(", ", events.Select(e => "\"" + NativeModules.CamelCase(e.Name) + "\""));
        if (!taken.Contains("on"))
        {
            yield return new NativeMethod("on", $"Calls handler(e) each time the event happens, with the event's arguments. Events: {names}.",
                ResultKind.Nil, (interpreter, self, a) => On(interpreter, self, a[0], a[1]), "on(event, handler)");
        }

        if (!taken.Contains("off"))
        {
            yield return new NativeMethod("off", "Stops calling a handler that on gave the event. Returns true if it was there.",
                ResultKind.Bool, (_, self, a) => SmoltObject.FromBool(Off(self, a[0], a[1])), "off(event, handler)");
        }
    }

    private static SmoltObject On(Interpreter interpreter, SmoltObject self, SmoltObject name, SmoltObject handler)
    {
        object target = self.AsNative()!.Value;
        EventInfo info = Find(target, name);
        if (handler.AsCallable() == null)
            throw new RuntimeError($"on expects a function for the handler but got {handler.TypeName}.");

        Type type = info.EventHandlerType!;
        Delegate handlerDelegate = ScriptCallback.For(type, interpreter, handler, senderLast: ScriptCallback.IsHandlerShaped(type));
        info.AddEventHandler(target, handlerDelegate);
        lock (Subscriptions)
            Subscriptions.GetOrCreateValue(target).Add(new Subscription(info, handler, handlerDelegate));

        return SmoltObject.Nil;
    }

    private static bool Off(SmoltObject self, SmoltObject name, SmoltObject handler)
    {
        object target = self.AsNative()!.Value;
        EventInfo info = Find(target, name);
        Subscription? found;
        lock (Subscriptions)
        {
            if (!Subscriptions.TryGetValue(target, out List<Subscription>? list))
                return false;

            found = list.FirstOrDefault(s => s.Event == info && s.Handler == handler);
            if (found == null)
                return false;

            list.Remove(found);
        }

        info.RemoveEventHandler(target, found.Delegate);
        return true;
    }

    private static EventInfo Find(object target, SmoltObject name)
    {
        string text = name.AsString() ?? throw new RuntimeError($"Expected the event's name as a string but got {name.TypeName}.");
        EventInfo[] events = target.GetType().GetEvents(BindingFlags.Public | BindingFlags.Instance);
        return events.FirstOrDefault(e => string.Equals(e.Name, text, StringComparison.OrdinalIgnoreCase))
               ?? throw new RuntimeError($"{target.GetType().Name} has no event '{text}'; it has {string.Join(", ", events.Select(e => NativeModules.CamelCase(e.Name)))}.");
    }
}
