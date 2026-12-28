using Smolt.Ast;

namespace Smolt.Runtime;

/// <summary>
/// Checks a call's arguments against the parameters' type hints as a function is entered: a
/// built-in type's name ("number", "list"), a class (an instance of it or a subclass fits), a host
/// type, or several of those as a union, "number | string", which any of them fits. Nil fits every
/// hint; a union may say "| nil" to show it's expected.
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
    public static void Check(
        Interpreter interpreter,
        IFunctionNode function,
        string name,
        Environment env,
        Environment? closure,
        GlobalBinding? globals
    )
    {
        foreach (int i in function.HintedParameters)
        {
            SmoltObject value = env.Values[i];
            TypeHint hint = function.ParameterHints[i]!;
            if (!Fits(interpreter, value, hint, closure, globals))
                throw new RuntimeError(
                    $"{name}({function.Parameters[i].Lexeme}: {hint.Text}) was given {Describe(value)}."
                );
        }
    }

    /// <summary>A function's result against its return hint, read in the scope the function was declared in.</summary>
    public static void CheckReturn(Interpreter interpreter, ReturnStmt returned, SmoltObject value)
    {
        ReturnCheck check = returned.Check!;
        if (value.IsNil)
            return;

        Environment? closure = interpreter.environment;
        for (int i = 0; i < check.Depth; i++)
            closure = closure?.Enclosing;
        if (!Fits(interpreter, value, check.Hint, closure, null))
            throw new RuntimeError(
                returned.Keyword,
                $"{check.Function}() should return {check.Hint.Text}, but returned {Describe(value)}."
            )
            {
                Kind = ErrorKinds.Type,
            };
    }

    private static bool Fits(
        Interpreter interpreter,
        SmoltObject value,
        TypeHint hint,
        Environment? closure,
        GlobalBinding? globals
    )
    {
        if (value.IsNil)
            return true;

        if (hint.IsUnion)
            return hint.Options.Any(option => Fits(interpreter, value, option, closure, globals));

        if (hint.IsNil)
            return false;

        if (hint.IsBuiltin)
            return FitsBuiltin(value, hint.Base);

        return OfType(value, interpreter.HintValue(hint.Type, closure, globals)) ?? true;
    }

    /// <summary>
    /// Whether a catch typed with this hint takes what was thrown. Unlike a parameter's check, nil
    /// fits only a hint that says "nil", and a hint that names nothing, or something that isn't a
    /// type, takes nothing, so a misspelt type lets the error go on rather than hiding it.
    /// </summary>
    /// <param name="scope">The environment the try statement runs in, where the hint was resolved.</param>
    public static bool Takes(
        Interpreter interpreter,
        SmoltObject value,
        TypeHint hint,
        Environment? scope
    )
    {
        if (hint.IsUnion)
            return hint.Options.Any(option => Takes(interpreter, value, option, scope));

        if (hint.IsNil || value.IsNil)
            return hint.IsNil && value.IsNil;

        if (hint.IsBuiltin)
            return FitsBuiltin(value, hint.Base);

        return OfType(value, interpreter.HintValue(hint.Type, scope, null)) ?? false;
    }

    /// <summary>Whether a value is of a class, trait, enum or host type; null when <paramref name="type"/> isn't one.</summary>
    private static bool? OfType(SmoltObject value, SmoltObject? type)
    {
        if (type?.AsClass() is { } @class)
            return value.AsSmoltInstance() is { } instance && instance.Class.IsOrInherits(@class);

        if (type?.AsScriptEnum() is { } scriptEnum)
            return scriptEnum.Has(value);

        if (type?.AsTrait() is { } trait)
            return value.AsSmoltInstance() is { } instance && instance.Class.HasTrait(trait);

        // A type the host added (or a .NET namespace's): a .NET object of it or a derived type, or an enum value.
        if (type?.AsHostType() is { } hostType)
            return hostType.Has(value);

        return null;
    }

    /// <summary>Whether a value is of a built-in hint's type, named as type() names it. "function" is anything callable.</summary>
    public static bool FitsBuiltin(SmoltObject value, string hint) =>
        hint switch
        {
            "number" => value.IsNumber,
            "string" => value.IsStr,
            "boolean" => value.IsBool,
            "list" => value.IsList,
            "set" => value.IsSet,
            "map" => value.IsMap,
            "function" => value.IsCallable,
            "generator" => Interpreter.GeneratorOf(value) != null,
            _ => true,
        };

    /// <summary>"a string", "an Order" (an instance of the class Order), "a HttpResponse" (a host object).</summary>
    public static string Describe(SmoltObject value) =>
        value switch
        {
            _ when value.AsSmoltInstance() is { } instance => WithArticle(instance.Class.Name),
            _ when value.AsNative() is { } native => WithArticle(native.Type.Name),
            _ when value.EnumTypeName is { } enumName => WithArticle(enumName),
            _ when value.IsNil => "nil",
            _ => WithArticle(value.TypeName),
        };

    public static string WithArticle(string name) =>
        ("aeiouAEIOU".Contains(name[0]) ? "an " : "a ") + name;
}
