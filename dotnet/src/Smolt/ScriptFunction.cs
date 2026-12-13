using Smolt.Ast;
using Smolt.Parser;

namespace Smolt;

/// <summary>
/// A function a script declares at its top level, as a host sees it before calling it: its name,
/// parameters and hints. Read from <see cref="SmoltScript.Functions"/> or
/// <see cref="AnalysisResult.Functions"/>, so a host can check that a script defines what it
/// will call without walking the syntax tree.
/// </summary>
/// <param name="Name">The name it is called by.</param>
/// <param name="Parameters">Its parameters, in order; a rest parameter ("...rest") last.</param>
/// <param name="ReturnHint">The hint for what it returns, "): number", as written; null when it has none.</param>
/// <param name="IsLambda">Declared as "let name = (x) => ..." (or "lambda"), rather than with "fun".</param>
/// <param name="Line">The 1-based line of its name.</param>
/// <param name="Column">The 1-based column of its name, in UTF-16 units.</param>
/// <param name="File">The full path of the file it is in; null for a script compiled without one.</param>
/// <param name="Documentation">The '//' comment lines directly above it; null when there are none.</param>
public sealed record ScriptFunction(
    string Name,
    IReadOnlyList<ScriptParameter> Parameters,
    string? ReturnHint,
    bool IsLambda,
    int Line,
    int Column,
    string? File,
    string? Documentation
)
{
    /// <summary>Whether its last parameter is a rest parameter, "...rest", which takes any number of arguments.</summary>
    public bool HasRest => Parameters.Count > 0 && Parameters[^1].IsRest;

    /// <summary>How many arguments it needs: the parameters with no default, not counting a rest parameter.</summary>
    public int MinArity => Parameters.Count(p => p is { IsRest: false, Default: null });

    /// <summary>The most arguments it takes; null with a rest parameter, which takes any number.</summary>
    public int? MaxArity => HasRest ? null : Parameters.Count;

    /// <summary>Whether a call with this many arguments is accepted, as the call's arity check sees it.</summary>
    public bool Accepts(int arguments) =>
        arguments >= MinArity && (MaxArity == null || arguments <= MaxArity);

    /// <summary>How hover and help() show it: "discount(order: Order, rate = 5): number".</summary>
    public string Signature =>
        Name
        + "("
        + string.Join(", ", Parameters)
        + ")"
        + (ReturnHint == null ? "" : ": " + ReturnHint);

    /// <summary>
    /// The top-level functions in a script's statements, in the order they are declared. A name
    /// declared more than once is listed once, as its last declaration, which is the one a run leaves.
    /// </summary>
    internal static IReadOnlyList<ScriptFunction> Of(IEnumerable<Stmt> statements)
    {
        Dictionary<string, ScriptFunction> byName = [];
        foreach (Stmt statement in statements)
        {
            ScriptFunction? function = statement switch
            {
                FunctionStmt f => From(f.Name, f, isLambda: false, f.Documentation),
                VarStmt { Initializer: LambdaExpression lambda } v => From(
                    v.Name,
                    lambda,
                    isLambda: true,
                    lambda.Documentation
                ),
                _ => null,
            };

            if (function != null)
            {
                byName.Remove(function.Name);
                byName[function.Name] = function;
            }
        }

        return [.. byName.Values.OrderBy(f => f.Line).ThenBy(f => f.Column)];
    }

    private static ScriptFunction From(
        Token name,
        IFunctionNode function,
        bool isLambda,
        string? documentation
    )
    {
        List<Token> parameters = function.Parameters;
        List<ScriptParameter> list = parameters
            .Select(
                (p, i) =>
                    new ScriptParameter(
                        p.Lexeme,
                        function.ParameterHints.ElementAtOrDefault(i)?.Text,
                        function.Defaults.ElementAtOrDefault(i)?.Text,
                        function.HasRest && i == parameters.Count - 1
                    )
            )
            .ToList();

        return new ScriptFunction(
            name.Lexeme,
            list,
            function.ReturnHint?.Text,
            isLambda,
            name.Line,
            name.Column,
            name.File,
            string.IsNullOrEmpty(documentation) ? null : documentation
        );
    }
}

/// <summary>A parameter of a <see cref="ScriptFunction"/>.</summary>
/// <param name="Name">Its name, without the "..." of a rest parameter.</param>
/// <param name="Hint">Its type hint as written, "Order" or "shapes.Circle"; null when it has none.</param>
/// <param name="Default">Its default value's source text, "5"; null when it must be passed (and for a rest parameter).</param>
/// <param name="IsRest">Written "...name": it collects the remaining arguments as a list.</param>
public sealed record ScriptParameter(string Name, string? Hint, string? Default, bool IsRest)
{
    /// <summary>As signatures show it: "...rest", "order: Order", "rate = 5".</summary>
    public override string ToString()
    {
        string text = (IsRest ? "..." : "") + Name + (Hint == null ? "" : ": " + Hint);
        return Default == null ? text : $"{text} = {Default}";
    }
}
