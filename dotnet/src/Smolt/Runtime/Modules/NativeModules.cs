using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using Smolt.Modules;

namespace Smolt.Runtime;

/// <summary>
/// Turns .NET types into what scripts see: a class marked <see cref="SmoltModuleAttribute"/>
/// into a module, from its public static members, and the type of an object a module returned
/// into its public instance members. Names become camelCase. Built once per type.
/// </summary>
public static class NativeModules
{
    private static readonly ConcurrentDictionary<Type, NativeType> Modules = new();
    private static readonly ConcurrentDictionary<Type, NativeType> Objects = new();
    private static readonly ConcurrentDictionary<(Type, string), NativeType> InstanceModules =
        new();
    private static readonly ConcurrentDictionary<(Type, string), NativeType> StaticMembers = new();
    private static readonly ConcurrentDictionary<(Type, string), NativeMethod?> Constructors =
        new();

    public static bool IsModule(Type type) =>
        type.GetCustomAttribute<SmoltModuleAttribute>() != null;

    /// <summary>The name a module class is used by in scripts.</summary>
    public static string ModuleName(Type type) =>
        type.GetCustomAttribute<SmoltModuleAttribute>()?.Name
        ?? throw new ArgumentException(
            $"{type.FullName} has no [SmoltModule] attribute.",
            nameof(type)
        );

    /// <summary>The functions and values of a module class.</summary>
    public static NativeType TypeOfModule(Type type) =>
        Modules.GetOrAdd(type, t => Build(t, ModuleName(t), instance: false));

    /// <summary>The properties and methods of an object a module returned.</summary>
    public static NativeType TypeOfObject(Type type) =>
        Objects.GetOrAdd(type, t => Build(t, t.Name, instance: true, settable: true));

    /// <summary>A module made from an object a host gave: its public instance members, under the module's name.</summary>
    public static NativeType TypeOfModuleInstance(Type type, string name) =>
        InstanceModules.GetOrAdd((type, name), key => Build(key.Item1, key.Item2, instance: true));

    /// <summary>The public static members of a type the host added, reached through its name: Discount.none.</summary>
    public static NativeType TypeOfStatics(Type type, string name) =>
        StaticMembers.GetOrAdd((type, name), key =>
            key.Item1.IsEnum
                ? Library.EnumType(key.Item1, key.Item2)
                : Build(key.Item1, key.Item2, instance: false)
        );

    /// <summary>
    /// A type's public constructors as one function named after it, picking the overload by the
    /// arguments as a module function does; null when it has none.
    /// </summary>
    public static NativeMethod? ConstructorOf(Type type, string name) =>
        Constructors.GetOrAdd((type, name), key =>
        {
            List<MethodBase> constructors =
            [
                .. key
                    .Item1.GetConstructors(BindingFlags.Public | BindingFlags.Instance)
                    .Where(c => c.GetParameters().All(Passable)),
            ];
            Type type = key.Item1;
            // A struct can always be made with no arguments, though it declares no such constructor.
            bool byDefault =
                type.IsValueType
                && !type.IsEnum
                && constructors.All(c => c.GetParameters().Length > 0);
            if (type.IsAbstract || type.IsEnum || constructors.Count == 0 && !byDefault)
                return null;

            NativeMethod? method =
                constructors.Count == 0 ? null : Method("", key.Item2, constructors);
            string documentation = method?.Documentation is { Length: > 0 } text
                ? text
                : DocOf(type);
            string[] signatures =
            [
                .. byDefault ? [$"{key.Item2}()"] : Array.Empty<string>(),
                .. method?.Signatures ?? [],
            ];
            return new NativeMethod(
                key.Item2,
                documentation,
                ResultKind.Unknown,
                (interpreter, self, arguments) =>
                    byDefault && arguments.Length == 0
                        ? Interop.FromClr(Activator.CreateInstance(type))
                        : method!.Invoke(interpreter, self, arguments),
                signatures
            )
            {
                ReturnsObject = new Lazy<NativeType>(() => TypeOfObject(ObjectType(type) ?? type)),
                Named = method?.Named,
                Parameters = method?.Parameters ?? [],
            };
        });

    /// <summary>A function made from a delegate: its parameters are converted as a module function's are.</summary>
    public static NativeMethod FunctionOf(
        string name,
        Delegate function,
        string? documentation = null
    )
    {
        NativeMethod method = Method("", name, [function.Method], function.Target);
        return documentation == null
            ? method
            : new NativeMethod(
                name,
                documentation,
                method.Returns,
                method.Invoke,
                method.Signatures.ToArray()
            )
            {
                ReturnsObject = method.ReturnsObject,
                Named = method.Named,
                Parameters = method.Parameters,
            };
    }

    /// <summary>A delegate the host gave as a value, such as a property's, as a function that calls it.</summary>
    internal static NativeMethod OfDelegate(Delegate function) =>
        Method("", "function", [function.GetType().GetMethod("Invoke")!], function);

    public static string CamelCase(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    /// <summary>toList() on a .NET object that holds items: a copy of them as a list.</summary>
    private static readonly NativeMethod ToList = new(
        "toList",
        "Returns the object's items as a list. A for loop over the object goes through them too.",
        ResultKind.List,
        (_, self, _) => new SmoltObject(new SmoltList(Interop.ItemsOf(self)!)),
        "toList()"
    );

    /// <param name="settable">Whether scripts may set its settable properties: an object's, not a module's.</param>
    private static NativeType Build(Type type, string name, bool instance, bool settable = false)
    {
        BindingFlags flags =
            BindingFlags.Public | (instance ? BindingFlags.Instance : BindingFlags.Static);

        List<MethodInfo> values = instance ? [] : type.GetMethods(flags).Where(IsValue).ToList();
        List<NativeMethod> methods = type.GetMethods(flags)
            .Where(m => IsCallable(m) && !values.Contains(m))
            .GroupBy(m => CamelCase(m.Name))
            // object's own methods (toString, equals, getHashCode) are left out, unless the type has
            // overloads of its own by that name: then StringBuilder's toString() stays beside
            // toString(startIndex, length).
            .Where(group =>
                !instance || group.Any(m => m.GetBaseDefinition().DeclaringType != typeof(object))
            )
            .Select(group => Method(name, group.Key, group.ToList()))
            .ToList();

        HashSet<string> taken = methods.Select(m => m.Name).ToHashSet();
        if (instance)
        {
            methods.AddRange(ScriptEvents.MethodsFor(type, taken));
            if (typeof(IEnumerable).IsAssignableFrom(type) && !taken.Contains("toList"))
                methods.Add(ToList);
            taken.UnionWith(methods.Select(m => m.Name));
        }

        List<NativeProperty> properties = [];

        foreach (PropertyInfo property in type.GetProperties(flags))
        {
            if (
                property.GetMethod is not { IsPublic: true }
                || property.GetIndexParameters().Length > 0
                || property.PropertyType.IsByRefLike
                || !taken.Add(CamelCase(property.Name))
            )
                continue;

            string propertyName = CamelCase(property.Name);
            properties.Add(
                new NativeProperty(
                    propertyName,
                    propertyName,
                    DocOf(property),
                    Interop.KindOf(Awaited(property.PropertyType)),
                    Getter(property, $"{name}.{propertyName}", instance)
                )
                {
                    Set =
                        settable && IsSettable(property)
                            ? Setter(property, name, propertyName)
                            : null,
                    ReturnsObject = ObjectTypeOf(Awaited(property.PropertyType)),
                }
            );
        }

        foreach (MethodInfo value in values)
        {
            string valueName = CamelCase(value.Name);
            if (taken.Add(valueName))
            {
                properties.Add(
                    new NativeProperty(
                        valueName,
                        valueName,
                        DocOf(value),
                        Interop.KindOf(Awaited(value.ReturnType)),
                        (interpreter, _) =>
                            Guarded(
                                $"{name}.{valueName}",
                                interpreter,
                                context =>
                                    value.Invoke(
                                        null,
                                        BindingFlags.DoNotWrapExceptions,
                                        null,
                                        [context],
                                        CultureInfo.InvariantCulture
                                    ),
                                interpreter
                            )
                    )
                );
            }
        }

        if (!instance)
        {
            foreach (FieldInfo field in type.GetFields(flags))
            {
                // A name in capitals keeps them, as in Math.PI; the editor shows a constant's value.
                string fieldName = field.Name.All(c => !char.IsLower(c))
                    ? field.Name
                    : CamelCase(field.Name);
                if (!taken.Add(fieldName))
                    continue;

                string signature =
                    (field.IsLiteral || field.IsInitOnly) && ShownValue(field) is { } shown
                        ? $"{fieldName} = {shown}"
                        : fieldName;
                properties.Add(
                    new NativeProperty(
                        fieldName,
                        signature,
                        DocOf(field),
                        Interop.KindOf(field.FieldType),
                        (_, _) => Interop.FromClr(field.GetValue(null))
                    )
                );
            }
        }

        return new NativeType(name, DocOf(type), methods, properties)
        {
            ClrType = instance ? type : null,
        };
    }

    /// <summary>
    /// Whether a script may set a property: it has a public setter that isn't init-only, since an
    /// init accessor is for the object's construction only.
    /// </summary>
    private static bool IsSettable(PropertyInfo property) =>
        property.SetMethod is { IsPublic: true } setter
        && !setter
            .ReturnParameter.GetRequiredCustomModifiers()
            .Contains(typeof(System.Runtime.CompilerServices.IsExternalInit))
        && !property.PropertyType.IsByRefLike;

    /// <summary>
    /// Reads a property of a .NET object (or a static one), through a delegate compiled once it is
    /// used (<see cref="Invokers.Getter"/>), made when first read so a type's other properties cost nothing.
    /// </summary>
    /// <param name="qualified">How an error names it: "Order.total".</param>
    private static Func<Interpreter, SmoltObject, SmoltObject> Getter(
        PropertyInfo property,
        string qualified,
        bool instance
    )
    {
        if (Invokers.IsPlain(property.PropertyType))
        {
            // A number, string or the like: read straight into a Smolt value, with no boxing.
            Tiered<Func<object?, SmoltObject>>? value = null;
            return (_, self) =>
            {
                Func<object?, SmoltObject> read = (
                    value ??= Invokers.ValueGetter(property)
                ).Current;
                try
                {
                    return read(Target(self, instance));
                }
                catch (Exception e) when (e is not RuntimeError)
                {
                    throw Failed(qualified, e);
                }
            };
        }

        Tiered<Func<object?, object?>>? getter = null;
        return (interpreter, self) =>
            Guarded(
                qualified,
                interpreter,
                (getter ??= Invokers.Getter(property)).Current,
                Target(self, instance)
            );
    }

    /// <summary>Sets a .NET object's property, converting the value as an argument is: "Order expects a Decision for decision".</summary>
    private static Action<Interpreter, SmoltObject, SmoltObject> Setter(
        PropertyInfo property,
        string owner,
        string propertyName
    )
    {
        bool acceptsNull = Interop.AcceptsNull(property);
        string qualified = $"{owner}.{propertyName}";
        Tiered<Action<object, object?>>? setter = null;
        return (interpreter, self, value) =>
        {
            object? converted = Interop.ToClr(
                value,
                property.PropertyType,
                acceptsNull,
                owner,
                propertyName,
                interpreter
            );
            Action<object, object?> set = (setter ??= Invokers.Setter(property)).Current;
            Guarded(
                qualified,
                interpreter,
                target =>
                {
                    set(target!, converted);
                    return null;
                },
                self.AsNative()!.Value
            );
        };
    }

    /// <summary>
    /// The .NET type whose members a value of this type has in a script: a class other than object
    /// that isn't a list, map or the like, or Date for the date types. Null for any other type.
    /// </summary>
    private static Type? ObjectType(Type type) =>
        Dates.Is(Nullable.GetUnderlyingType(type) ?? type) ? typeof(StandardLibrary.Date)
        : type.IsClass && type != typeof(object) && Interop.KindOf(type) == ResultKind.Unknown
            ? type
        : null;

    private static bool IsCallable(MethodInfo method) =>
        !method.IsSpecialName
        && !method.IsGenericMethodDefinition
        && !method.ReturnType.IsByRefLike
        && method.GetParameters().All(Passable);

    /// <summary>
    /// Whether reflection can pass a script's value for a parameter: not by reference, a pointer
    /// or a ref struct such as Span&lt;char&gt;, which can't be boxed.
    /// </summary>
    private static bool Passable(ParameterInfo parameter) =>
        !parameter.ParameterType.IsByRef
        && !parameter.ParameterType.IsPointer
        && !parameter.ParameterType.IsByRefLike;

    /// <summary>A [Value] method, read as a value: it must take only the script context.</summary>
    private static bool IsValue(MethodInfo method)
    {
        if (method.GetCustomAttribute<ValueAttribute>() == null)
            return false;

        return
            method.GetParameters() is [{ ParameterType: var only }]
            && only == typeof(IScriptContext)
            ? true
            : throw new InvalidOperationException(
                $"{method.DeclaringType?.Name}.{method.Name} is marked [Value], so its only parameter must be an IScriptContext."
            );
    }

    /// <summary>A member's [Doc] text, with lines run together, since a long one is often written over several.</summary>
    internal static string DocOf(MemberInfo member) =>
        member.GetCustomAttribute<DocAttribute>()?.Text is { } text
            ? string.Join(
                " ",
                text.Split(
                    '\n',
                    StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries
                )
            )
            : "";

    private static object? Target(SmoltObject self, bool instance) =>
        instance ? self.AsNative()!.Value : null;

    /// <summary>One function, from the overloads that share its name.</summary>
    /// <param name="target">For a delegate: the object its method is called on.</param>
    private static NativeMethod Method(
        string owner,
        string name,
        IReadOnlyList<MethodBase> overloads,
        object? target = null
    )
    {
        List<Overload> candidates = overloads.Select(m => new Overload(m, target)).ToList();
        OverloadOrders orders = new(candidates);

        string[] signatures = candidates
            .SelectMany(o =>
                Enumerable
                    .Range(o.Required, o.Parameters.Length - o.Required + 1)
                    .Select(count =>
                        (
                            count,
                            text: $"{name}({string.Join(", ", o.Parameters.Take(count).Select(p => p.Name))})"
                        )
                    )
            )
            .DistinctBy(s => s.count)
            .OrderBy(s => s.count)
            .Select(s => s.text)
            .ToArray();

        ResultKind[] kinds = candidates
            .Select(o => Interop.KindOf(Awaited(o.ReturnType)))
            .Distinct()
            .ToArray();
        string documentation = overloads.Select(DocOf).FirstOrDefault(d => d.Length > 0) ?? "";
        string qualified = owner == "" ? name : $"{owner}.{name}";

        Type[] results = candidates.Select(o => Awaited(o.ReturnType)).Distinct().ToArray();

        return new NativeMethod(
            name,
            documentation,
            kinds.Length == 1 ? kinds[0] : ResultKind.Unknown,
            (interpreter, self, arguments) =>
                Call(qualified, candidates, orders, interpreter, self, arguments),
            signatures
        )
        {
            ReturnsObject = results is [var result] ? ObjectTypeOf(result) : null,
            Parameters = ShapesOf(candidates),
            Named = (interpreter, self, positional, names, named, called) =>
                CallNamed(
                    qualified,
                    candidates,
                    interpreter,
                    self,
                    positional,
                    names,
                    named,
                    called
                ),
        };
    }

    /// <summary>The shape at each position that every overload having it agrees on, else null.</summary>
    private static HostShape?[] ShapesOf(List<Overload> candidates)
    {
        int width = candidates.Max(o => o.Parameters.Length);
        HostShape?[] shapes = new HostShape?[width];
        for (int i = 0; i < width; i++)
        {
            Type[] types = candidates
                .Where(o => o.Parameters.Length > i)
                .Select(o => o.Parameters[i].ParameterType)
                .Distinct()
                .ToArray();
            shapes[i] = types is [var only] ? HostShape.Of(only) : null;
        }
        return shapes;
    }

    /// <summary>
    /// A call with named arguments: the first overload whose parameters take every name, and
    /// that is given every parameter it needs, is called. A parameter left out before the last
    /// one given takes its default, as it would in C#.
    /// </summary>
    private static SmoltObject CallNamed(
        string function,
        List<Overload> candidates,
        Interpreter interpreter,
        SmoltObject self,
        SmoltObject[] positional,
        IReadOnlyList<Parser.Token> names,
        SmoltObject[] named,
        string called
    )
    {
        for (int i = 1; i < names.Count; i++)
        for (int j = 0; j < i; j++)
            if (string.Equals(names[i].Lexeme, names[j].Lexeme, StringComparison.OrdinalIgnoreCase))
                throw Mistake(names[i], $"'{names[i].Lexeme}' is given more than once.");

        Parser.Token? unknown = null;
        string? missing = null;
        foreach (Overload overload in candidates)
        {
            ParameterInfo[] parameters = overload.Parameters;
            if (positional.Length > parameters.Length)
                continue;

            SmoltObject[] arguments = new SmoltObject[parameters.Length];
            bool[] given = new bool[parameters.Length];
            positional.CopyTo(arguments, 0);
            Array.Fill(given, true, 0, positional.Length);

            bool fits = true;
            for (int k = 0; k < names.Count && fits; k++)
            {
                int slot = Array.FindIndex(parameters, p =>
                    string.Equals(p.Name, names[k].Lexeme, StringComparison.OrdinalIgnoreCase)
                );
                if (slot < 0)
                {
                    unknown ??= names[k];
                    fits = false;
                }
                else if (given[slot])
                    throw Mistake(names[k], $"'{names[k].Lexeme}' is given more than once.");
                else
                {
                    arguments[slot] = named[k];
                    given[slot] = true;
                }
            }

            ParameterInfo? lacking = parameters
                .Where((p, i) => !given[i] && !p.IsOptional)
                .FirstOrDefault();
            if (fits && lacking != null)
            {
                missing ??= lacking.Name;
                fits = false;
            }

            if (!fits)
                continue;

            int count = Array.LastIndexOf(given, true) + 1;
            bool[] skipped = given[..count].Select(g => !g).ToArray();
            return overload.Invoke(
                function,
                interpreter,
                self,
                overload.Convert(arguments[..count], interpreter, function, skipped)
            );
        }

        if (missing != null)
            throw new RuntimeError($"{called} was given no argument for '{missing}'.")
            {
                Kind = ErrorKinds.Arguments,
            };
        if (unknown != null)
            throw Mistake(unknown, $"{called} has no parameter named '{unknown.Lexeme}'.");
        throw new RuntimeError(
            $"{called} can't take {positional.Length} arguments before the named ones."
        )
        {
            Kind = ErrorKinds.Arguments,
        };
    }

    private static RuntimeError Mistake(Parser.Token at, string message) =>
        new(at, message) { Kind = ErrorKinds.Arguments };

    /// <summary>
    /// What a value of a .NET type has, when a script sees it as an object (a class other than
    /// object, string and the collections), an enum value or a Date (the date types); null for
    /// other types. Lazy, as an
    /// object's members can be of its own type.
    /// </summary>
    internal static Lazy<NativeType>? ObjectTypeOf(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (Dates.Is(type))
            return new Lazy<NativeType>(() => TypeOfObject(typeof(StandardLibrary.Date)));

        if (type.IsEnum)
            return new Lazy<NativeType>(() => Library.EnumValues(type, type.Name));

        bool isObject =
            type.IsClass
            && type != typeof(object)
            && type != typeof(ScriptValue)
            && !typeof(Delegate).IsAssignableFrom(type)
            && Interop.KindOf(type) == ResultKind.Unknown;
        return isObject ? new Lazy<NativeType>(() => TypeOfObject(type)) : null;
    }

    /// <summary>
    /// Calls the first overload that takes this many arguments of these types. Overloads with
    /// exactly that many parameters come first, then those without int or long parameters, then
    /// those whose number types fit the arguments: decimal for an exact number, double for a double.
    /// </summary>
    private static SmoltObject Call(
        string function,
        List<Overload> candidates,
        OverloadOrders orders,
        Interpreter interpreter,
        SmoltObject self,
        SmoltObject[] arguments
    )
    {
        // One overload needs no choosing, which is most methods.
        if (candidates is [{ } only])
        {
            return arguments.Length >= only.Required && arguments.Length <= only.Parameters.Length
                ? only.Call(function, interpreter, self, arguments)
                : throw new RuntimeError($"{function} can't take {arguments.Length} arguments.");
        }

        RuntimeError? firstError = null;
        foreach (Overload overload in orders.For(arguments))
        {
            object?[] values;
            try
            {
                values = overload.Convert(arguments, interpreter, function);
            }
            catch (RuntimeError e)
            {
                firstError ??= e;
                continue;
            }

            return overload.Invoke(function, interpreter, self, values);
        }

        throw firstError
            ?? new RuntimeError($"{function} can't take {arguments.Length} arguments.");
    }

    /// <summary>
    /// The order <see cref="Call"/> tries a method's overloads in, kept for each shape of
    /// arguments. The order depends only on how many arguments there are and which are exact
    /// numbers, doubles or neither, so each shape is sorted once rather than at every call.
    /// </summary>
    private sealed class OverloadOrders(List<Overload> candidates)
    {
        // Enough for every shape a script is likely to call one method with.
        private const int MostKept = 64;

        private readonly ConcurrentDictionary<ulong, Overload[]> orders = new();

        public Overload[] For(SmoltObject[] arguments)
        {
            if (ShapeOf(arguments) is not { } shape)
                return Ordered(candidates, arguments);
            if (orders.TryGetValue(shape, out Overload[]? order))
                return order;

            order = Ordered(candidates, arguments);
            if (orders.Count < MostKept)
                orders.TryAdd(shape, order);
            return order;
        }

        /// <summary>The count in the low bits, then two bits an argument; null past what a ulong holds.</summary>
        private static ulong? ShapeOf(SmoltObject[] arguments)
        {
            if (arguments.Length > 29)
                return null;

            ulong shape = (ulong)arguments.Length;
            for (int i = 0; i < arguments.Length; i++)
            {
                ulong form =
                    !arguments[i].IsNumber ? 0UL
                    : arguments[i].IsExact ? 1UL
                    : 2UL;
                shape |= form << (5 + 2 * i);
            }

            return shape;
        }

        /// <summary>
        /// Those that take this many arguments: first those with exactly that many parameters,
        /// then those without int or long parameters, then those whose number types fit the
        /// arguments.
        /// </summary>
        private static Overload[] Ordered(List<Overload> candidates, SmoltObject[] arguments) =>
            candidates
                .Where(o =>
                    arguments.Length >= o.Required && arguments.Length <= o.Parameters.Length
                )
                .OrderBy(o => o.Parameters.Length == arguments.Length ? 0 : 1)
                .ThenBy(o =>
                    o.Parameters.All(p =>
                        p.ParameterType != typeof(int) && p.ParameterType != typeof(long)
                    )
                        ? 0
                        : 1
                )
                .ThenBy(o => NumberMismatches(o.Parameters, arguments))
                .ToArray();
    }

    /// <summary>How many number arguments go to a parameter of the other form: an exact number to a double, a double to a decimal.</summary>
    private static int NumberMismatches(ParameterInfo[] parameters, SmoltObject[] arguments)
    {
        int mismatches = 0;
        for (int i = 0; i < arguments.Length && i < parameters.Length; i++)
        {
            if (!arguments[i].IsNumber)
                continue;

            Type type = Nullable.GetUnderlyingType(parameters[i].ParameterType)
                ?? parameters[i].ParameterType;
            if (
                arguments[i].IsExact
                    ? type == typeof(double) || type == typeof(float)
                    : type == typeof(decimal)
            )
                mismatches++;
        }

        return mismatches;
    }

    /// <summary>A constant's or read-only field's value as the editor shows it; null for one a script can't be given, such as a Type.</summary>
    private static string? ShownValue(FieldInfo field)
    {
        try
        {
            return Interop.FromClr(field.GetValue(null)).ToString();
        }
        catch (RuntimeError error) when (error.Kind == ErrorKinds.Refused)
        {
            return null;
        }
    }

    /// <summary>Runs module code on a target, turning what it throws into errors the script can catch.</summary>
    private static SmoltObject Guarded(
        string function,
        Interpreter interpreter,
        Func<object?, object?> run,
        object? target
    )
    {
        object? result;
        try
        {
            result = run(target);
            if (result is Task task)
                result = Await(task, interpreter.Cancellation);
        }
        catch (Exception e) when (e is not RuntimeError)
        {
            throw Failed(function, e);
        }

        return Interop.FromClr(result);
    }

    /// <summary>The error for an exception a .NET member threw.</summary>
    private static RuntimeError Failed(string function, Exception e) =>
        e switch
        {
            ScriptError => new RuntimeError(e.Message) { Kind = ErrorKinds.Module },
            // Module code that gives up because the script was stopped.
            OperationCanceledException => new RuntimeError("Execution cancelled."),
            _ => new RuntimeError($"{function} failed: {e.Message}") { Kind = ErrorKinds.Module },
        };

    /// <summary>
    /// What a function gives once awaited: T for Task&lt;T&gt;, void for Task, and the type itself
    /// for anything else.
    /// </summary>
    private static Type Awaited(Type type) =>
        type == typeof(Task) ? typeof(void)
        : type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>)
            ? type.GetGenericArguments()[0]
        : type;

    /// <summary>
    /// Waits on the script's thread for a task a module function returned, giving up when the
    /// script is stopped even if the task doesn't, and returns its result.
    /// </summary>
    private static object? Await(Task task, CancellationToken cancellation)
    {
        try
        {
            task.Wait(cancellation);
        }
        catch (AggregateException e) when (e.InnerExceptions.Count == 1)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e.InnerException!);
        }

        // A Task<T> has a result; a plain Task's runtime type may still be generic, over VoidTaskResult.
        PropertyInfo? result = task.GetType().IsGenericType
            ? task.GetType().GetProperty(nameof(Task<object>.Result))
            : null;
        return result != null && result.PropertyType.Name != "VoidTaskResult"
            ? result.GetValue(task)
            : null;
    }

    private sealed class Overload
    {
        private readonly bool takesContext;

        // Made when first called, so a type's other overloads cost nothing.
        private Prepared? prepared;

        public Overload(MethodBase method, object? target)
        {
            Method = method;
            Target = target;
            ParameterInfo[] all = method.GetParameters();
            takesContext = all.Length > 0 && all[0].ParameterType == typeof(IScriptContext);
            Parameters = takesContext ? all[1..] : all;
            Required = Parameters.Count(p => !p.IsOptional);
        }

        public MethodBase Method { get; }

        /// <summary>What it gives: the method's return type, or for a constructor the type it makes.</summary>
        public Type ReturnType =>
            Method is MethodInfo info ? info.ReturnType : Method.DeclaringType!;

        /// <summary>For a delegate: the object its method belongs to.</summary>
        public object? Target { get; }

        /// <summary>The parameters the script passes, leaving out the context.</summary>
        public ParameterInfo[] Parameters { get; }

        public int Required { get; }

        private Prepared Ready => prepared ??= new Prepared(Method, Parameters);

        /// <summary>Converts the arguments and calls it.</summary>
        public SmoltObject Call(
            string function,
            Interpreter interpreter,
            SmoltObject self,
            SmoltObject[] arguments
        ) => Invoke(function, interpreter, self, Convert(arguments, interpreter, function));

        /// <summary>Calls it with arguments already converted, on the object the script called it on unless it has its own.</summary>
        public SmoltObject Invoke(
            string function,
            Interpreter interpreter,
            SmoltObject self,
            object?[] values
        )
        {
            object? target =
                Method.IsStatic || Method is ConstructorInfo
                    ? null
                    : Target ?? self.AsNative()!.Value;
            Prepared ready = Ready;
            Func<object?, object?[], object?> invoke = ready.Fits(values)
                ? ready.Invoker.Current
                : ready.Invoker.Reflected;
            return Guarded(function, interpreter, CallWith, (invoke, target, values));
        }

        private static readonly Func<object?, object?> CallWith = state =>
        {
            var (invoke, target, values) = ((Func<object?, object?[], object?>, object?, object?[]))
                state!;
            return invoke(target, values);
        };

        public object?[] Convert(
            SmoltObject[] arguments,
            Interpreter interpreter,
            string function,
            bool[]? skipped = null
        )
        {
            Prepared ready = Ready;
            int offset = takesContext ? 1 : 0;
            object?[] values = new object?[Parameters.Length + offset];
            if (takesContext)
                values[0] = interpreter;

            for (int i = 0; i < Parameters.Length; i++)
            {
                values[i + offset] =
                    i < arguments.Length && skipped?[i] != true
                        ? Interop.ToClr(
                            arguments[i],
                            Parameters[i].ParameterType,
                            ready.AcceptsNull[i],
                            function,
                            ready.Names[i],
                            interpreter
                        )
                        : Type.Missing;
            }

            return values;
        }

        /// <summary>What calling an overload needs, worked out once: its invoker and its parameters' checks.</summary>
        private sealed class Prepared
        {
            // Each argument's type must be exactly this for the compiled call (null: anything goes);
            // reflection converts the rest as it always has.
            private readonly Type?[] types;
            private readonly bool[] valueTypes;

            public Prepared(MethodBase method, ParameterInfo[] parameters)
            {
                Invoker = Invokers.Method(method);
                AcceptsNull = parameters.Select(Interop.AcceptsNull).ToArray();
                Names = parameters.Select(p => p.Name ?? "argument").ToArray();
                ParameterInfo[] all = method.GetParameters();
                types = all.Select(p =>
                        p.ParameterType == typeof(object)
                            ? null
                            : Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType
                    )
                    .ToArray();
                valueTypes = all.Select(p =>
                        p.ParameterType.IsValueType
                        && Nullable.GetUnderlyingType(p.ParameterType) == null
                    )
                    .ToArray();
            }

            public Tiered<Func<object?, object?[], object?>> Invoker { get; }

            public bool[] AcceptsNull { get; }

            public string[] Names { get; }

            /// <summary>
            /// Whether the compiled call takes these values as reflection would: each of its
            /// parameter's type, none left out and no null for a value type.
            /// </summary>
            public bool Fits(object?[] values)
            {
                for (int i = 0; i < values.Length; i++)
                {
                    object? value = values[i];
                    if (
                        value == null
                            ? valueTypes[i]
                            : ReferenceEquals(value, Type.Missing)
                                || types[i] is { } type && !type.IsInstanceOfType(value)
                    )
                        return false;
                }

                return true;
            }
        }
    }
}
