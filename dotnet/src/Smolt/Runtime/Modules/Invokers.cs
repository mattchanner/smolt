using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;

namespace Smolt.Runtime;

/// <summary>
/// Delegates that read, set and call a .NET type's members, so that a script's member reads and
/// calls don't go through reflection each time. Each starts out calling through reflection and is
/// compiled from an expression tree at its second use (<see cref="Tiered{T}"/>), so a member a
/// script uses once costs no compile. Where a member can't be compiled, or calling it compiled
/// could differ from reflection, it stays with reflection. Neither wraps what the member throws.
/// </summary>
internal static class Invokers
{
    /// <summary>Reads a property of an object, or a static property given null.</summary>
    public static Tiered<Func<object?, object?>> Getter(PropertyInfo property)
    {
        MethodInfo get = property.GetMethod!;
        return new Tiered<Func<object?, object?>>(
            target =>
                get.Invoke(
                    target,
                    BindingFlags.DoNotWrapExceptions,
                    null,
                    null,
                    CultureInfo.InvariantCulture
                ),
            () =>
                Compile(get, target =>
                    Expression.Convert(
                        Expression.Property(Instance(get, target), property),
                        typeof(object)
                    )
                )
        );
    }

    /// <summary>
    /// Reads a property whose type is a plain value (<see cref="IsPlain"/>) straight into a Smolt
    /// value, as <see cref="Interop.FromClr"/> would make it, without boxing it on the way.
    /// </summary>
    public static Tiered<Func<object?, SmoltObject>> ValueGetter(PropertyInfo property)
    {
        MethodInfo get = property.GetMethod!;
        MethodInfo convert = PlainValues.Converters[property.PropertyType];
        return new Tiered<Func<object?, SmoltObject>>(
            target =>
                Interop.FromClr(
                    get.Invoke(
                        target,
                        BindingFlags.DoNotWrapExceptions,
                        null,
                        null,
                        CultureInfo.InvariantCulture
                    )
                ),
            () =>
                get.ContainsGenericParameters
                    ? null
                    : Try(() =>
                    {
                        ParameterExpression target = Expression.Parameter(typeof(object), "target");
                        return Expression
                            .Lambda<Func<object?, SmoltObject>>(
                                Expression.Call(
                                    convert,
                                    Expression.Property(Instance(get, target), property)
                                ),
                                target
                            )
                            .Compile();
                    })
        );
    }

    /// <summary>Whether <see cref="ValueGetter"/> can read a property of this type.</summary>
    public static bool IsPlain(Type type) => PlainValues.Converters.ContainsKey(type);

    /// <summary>
    /// Sets a property of an object. Always through reflection for a struct, since a compiled
    /// setter would set a copy rather than the boxed value.
    /// </summary>
    public static Tiered<Action<object, object?>> Setter(PropertyInfo property)
    {
        MethodInfo set = property.SetMethod!;
        return new Tiered<Action<object, object?>>(
            (target, value) =>
                set.Invoke(
                    target,
                    BindingFlags.DoNotWrapExceptions,
                    null,
                    [value],
                    CultureInfo.InvariantCulture
                ),
            () =>
            {
                if (set.IsStatic || property.DeclaringType is not { IsValueType: false } type)
                    return null;

                ParameterExpression target = Expression.Parameter(typeof(object), "target");
                ParameterExpression value = Expression.Parameter(typeof(object), "value");
                return Try(() =>
                    Expression
                        .Lambda<Action<object, object?>>(
                            Expression.Assign(
                                Expression.Property(Expression.Convert(target, type), property),
                                Expression.Convert(value, property.PropertyType)
                            ),
                            target,
                            value
                        )
                        .Compile()
                );
            }
        );
    }

    /// <summary>
    /// Calls a method (on the target, null for a static one) or a constructor. Compiled, it takes
    /// only arguments of exactly its parameters' types, none left out; an instance method of a
    /// struct stays with reflection, which calls it on the boxed value itself.
    /// </summary>
    public static Tiered<Func<object?, object?[], object?>> Method(MethodBase method) =>
        new(
            (target, values) =>
                method is ConstructorInfo constructor
                    ? constructor.Invoke(
                        BindingFlags.DoNotWrapExceptions,
                        null,
                        values,
                        CultureInfo.InvariantCulture
                    )
                    : method.Invoke(
                        target,
                        BindingFlags.DoNotWrapExceptions,
                        null,
                        values,
                        CultureInfo.InvariantCulture
                    ),
            () => Compile(method)
        );

    private static Func<object?, object?[], object?>? Compile(MethodBase method)
    {
        if (
            method.ContainsGenericParameters
            || !method.IsStatic
                && method is MethodInfo
                && method.DeclaringType is not { IsValueType: false }
        )
            return null;

        return Try(() =>
        {
            ParameterExpression target = Expression.Parameter(typeof(object), "target");
            ParameterExpression values = Expression.Parameter(typeof(object?[]), "values");
            Expression[] arguments = method
                .GetParameters()
                .Select(
                    (p, i) =>
                        (Expression)
                            Expression.Convert(
                                Expression.ArrayIndex(values, Expression.Constant(i)),
                                p.ParameterType
                            )
                )
                .ToArray();

            Expression call = method is ConstructorInfo constructor
                ? Expression.New(constructor, arguments)
                : Expression.Call(
                    Instance((MethodInfo)method, target),
                    (MethodInfo)method,
                    arguments
                );
            Expression body =
                call.Type == typeof(void)
                    ? Expression.Block(call, Expression.Constant(null, typeof(object)))
                    : Expression.Convert(call, typeof(object));
            return Expression
                .Lambda<Func<object?, object?[], object?>>(body, target, values)
                .Compile();
        });
    }

    private static Func<object?, object?>? Compile(
        MethodInfo accessor,
        Func<ParameterExpression, Expression> body
    ) =>
        accessor.ContainsGenericParameters
            ? null
            : Try(() =>
            {
                ParameterExpression target = Expression.Parameter(typeof(object), "target");
                return Expression.Lambda<Func<object?, object?>>(body(target), target).Compile();
            });

    /// <summary>The object an instance member is called on, cast to its type; null for a static member.</summary>
    private static Expression? Instance(MethodInfo method, ParameterExpression target) =>
        method.IsStatic ? null : Expression.Convert(target, method.DeclaringType!);

    /// <summary>The compiled delegate, or null when an expression tree can't express the member.</summary>
    private static T? Try<T>(Func<T> compile)
        where T : class
    {
        try
        {
            return compile();
        }
        catch (Exception e)
            when (e is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}

/// <summary>
/// A delegate that calls through reflection at its first use and is compiled at its second,
/// staying with reflection if it can't be. Two threads may both compile it; either result does.
/// </summary>
internal sealed class Tiered<T>(T reflected, Func<T?> compile)
    where T : class
{
    private T? compiled;
    private bool used;

    /// <summary>Through reflection, whatever has been compiled: for arguments the compiled delegate can't take.</summary>
    public T Reflected => reflected;

    /// <summary>The delegate to call now.</summary>
    public T Current => compiled ?? Next();

    private T Next()
    {
        if (!used)
        {
            used = true;
            return reflected;
        }

        return compiled = compile() ?? reflected;
    }
}

/// <summary>
/// The plain .NET values a compiled getter turns into Smolt values directly, each as
/// <see cref="Interop.FromClr"/> converts it, so the two never differ.
/// </summary>
internal static class PlainValues
{
    /// <summary>The method that converts each type, by the type.</summary>
    public static readonly IReadOnlyDictionary<Type, MethodInfo> Converters = typeof(PlainValues)
        .GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Where(method => method.Name == nameof(Of))
        .ToDictionary(method => method.GetParameters()[0].ParameterType);

    public static SmoltObject Of(string? value) =>
        value == null ? SmoltObject.Nil : new SmoltObject(value);

    public static SmoltObject Of(char value) => new(value.ToString());

    public static SmoltObject Of(bool value) => SmoltObject.FromBool(value);

    public static SmoltObject Of(double value) => new(value);

    public static SmoltObject Of(float value) => new((double)value);

    public static SmoltObject Of(decimal value) => Interop.HostNumber(new(value));

    public static SmoltObject Of(int value) => Interop.HostNumber(new(value));

    public static SmoltObject Of(long value) => Interop.HostNumber(new(value));

    public static SmoltObject Of(short value) => Interop.HostNumber(new((decimal)value));

    public static SmoltObject Of(byte value) => Interop.HostNumber(new((decimal)value));

    public static SmoltObject Of(sbyte value) => Interop.HostNumber(new((decimal)value));

    public static SmoltObject Of(ushort value) => Interop.HostNumber(new((decimal)value));

    public static SmoltObject Of(uint value) => Interop.HostNumber(new((decimal)value));

    public static SmoltObject Of(ulong value) => Interop.HostNumber(new((decimal)value));
}
