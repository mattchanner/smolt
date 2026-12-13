using Smolt.Ast;

namespace Smolt.Runtime;

/// <summary>
/// Checks a call's arguments against the parameters' type hints as a function is entered: a
/// built-in type's name ("number", "list"), a class (an instance of it or a subclass fits) or,
/// once hosts can add them, a host type. Nil fits every hint, since a hint can't say "or nil".
/// </summary>
/// <remarks>
/// Only parameters in <see cref="IFunctionNode.HintedParameters"/> are looked at, so a function
/// without hints pays one length test per call. A hint that names nothing, or something that isn't
/// a type, isn't checked: the editor reports it.
/// </remarks>
internal static class HintChecks
{
    /// <param name="name">The function as the error names it: "discount", "Order.total", "lambda".</param>
    /// <param name="closure">The environment the function was declared in, where its hints were resolved.</param>
    /// <param name="globals">The globals of the file the function came from.</param>
    public static void Check(Interpreter interpreter, IFunctionNode function, string name, Environment env,
        Environment? closure, GlobalBinding? globals)
    {
        foreach (int i in function.HintedParameters)
        {
            SmoltObject value = env.Values[i] ?? SmoltObject.Nil;
            TypeHint hint = function.ParameterHints[i]!;
            if (!Fits(interpreter, value, hint, closure, globals))
                throw new RuntimeError($"{name}({function.Parameters[i].Lexeme}: {hint.Text}) was given {Describe(value)}.");
        }
    }

    private static bool Fits(Interpreter interpreter, SmoltObject value, TypeHint hint, Environment? closure, GlobalBinding? globals)
    {
        if (value.IsNil)
            return true;

        if (hint.IsBuiltin)
            return FitsBuiltin(value, hint.Text);

        SmoltObject? type = interpreter.HintValue(hint.Type, closure, globals);
        if (type?.AsClass() is { } @class)
            return value.AsSmoltInstance() is { } instance && instance.Class.IsOrInherits(@class);

        if (type?.AsScriptEnum() is { } scriptEnum)
            return scriptEnum.Has(value);

        if (type != null && HostType(type) is { } clrType)
            return value.AsNative() is { } native ? clrType.IsInstanceOfType(native.Value) : value.AsEnum() is { } member && clrType.IsInstanceOfType(member);

        return true;
    }

    /// <summary>Whether a value is of a built-in hint's type, named as type() names it. "function" is anything callable.</summary>
    public static bool FitsBuiltin(SmoltObject value, string hint) => hint switch
    {
        "number" => value.IsNumber,
        "string" => value.IsStr,
        "boolean" => value.IsBool,
        "list" => value.IsList,
        "set" => value.IsSet,
        "map" => value.IsMap,
        "function" => value.IsCallable,
        _ => true
    };

    /// <summary>
    /// The .NET type a hint's value stands for, when it names a host type; null for anything else.
    /// </summary>
    /// <remarks>
    /// A type the host added with AddType; an argument fits when it is a <see cref="NativeObject"/>
    /// (or an enum value) whose value is of that type or one derived from it.
    /// </remarks>
    private static Type? HostType(SmoltObject type) => type.AsHostType()?.ClrType;

    /// <summary>"a string", "an Order" (an instance of the class Order), "a HttpResponse" (a host object).</summary>
    public static string Describe(SmoltObject value) => value switch
    {
        _ when value.AsSmoltInstance() is { } instance => WithArticle(instance.Class.Name),
        _ when value.AsNative() is { } native => WithArticle(native.Type.Name),
        _ when value.EnumTypeName is { } enumName => WithArticle(enumName),
        _ when value.IsNil => "nil",
        _ => WithArticle(value.TypeName)
    };

    public static string WithArticle(string name) =>
        ("aeiouAEIOU".Contains(name[0]) ? "an " : "a ") + name;
}
