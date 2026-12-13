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
