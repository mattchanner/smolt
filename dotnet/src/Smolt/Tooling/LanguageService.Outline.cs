using Smolt.Ast;
using Smolt.Parser;

namespace Smolt.Tooling;

public enum OutlineKind
{
    Class,
    Method,
    Field,
    Function,
    Variable,
    Enum,
    EnumMember,

    /// <summary>A trait; its children are its methods, required ones with the detail "required".</summary>
    Trait,
}

/// <summary>A declaration in the outline: a class, method, field, function, global variable, enum or enum member.</summary>
/// <param name="Detail">Parameters "(a, b)", a superclass "&lt; Base", a variable's inferred type, or an enum member's value.</param>
/// <param name="Line">Where the name is, 1-based.</param>
/// <param name="StartLine">The first line of the declaration, including its body.</param>
/// <param name="EndLine">The last line of the declaration, including its body.</param>
public sealed record OutlineItem(
    string Name,
    OutlineKind Kind,
    string Detail,
    int Line,
    int Column,
    int StartLine,
    int EndLine,
    IReadOnlyList<OutlineItem> Children
)
{
    /// <summary>The innermost item whose lines include a line, or null.</summary>
    public static OutlineItem? At(IReadOnlyList<OutlineItem> items, int line)
    {
        OutlineItem? found = null;
        for (IReadOnlyList<OutlineItem> level = items; ; )
        {
            OutlineItem? inner = level.LastOrDefault(i => i.StartLine <= line && line <= i.EndLine);
            if (inner == null)
                return found;

            found = inner;
            level = inner.Children;
        }
    }
}

public sealed partial class LanguageService
{
    /// <summary>The script's classes, enums, functions and global variables, for an outline of the script.</summary>
    public IReadOnlyList<OutlineItem> GetOutline() =>
        OutlineOf(Analysis.Statements, topLevel: true);

    private List<OutlineItem> OutlineOf(IEnumerable<Stmt> statements, bool topLevel)
    {
        List<OutlineItem> items = [];
        foreach (Stmt statement in statements)
        {
            switch (statement)
            {
                case ClassStmt @class:
                    items.Add(ClassItem(@class));
                    break;
                case EnumStmt @enum:
                    items.Add(
                        Item(
                            @enum.Name,
                            OutlineKind.Enum,
                            "",
                            @enum.Span,
                            @enum
                                .Members.Select(m =>
                                    Item(
                                        m.Name,
                                        OutlineKind.EnumMember,
                                        $"= {m.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                                        default,
                                        []
                                    )
                                )
                                .ToList()
                        )
                    );
                    break;
                case TraitStmt trait:
                    items.Add(
                        Item(
                            trait.Name,
                            OutlineKind.Trait,
                            "",
                            trait.Span,
                            trait
                                .Methods.Select(m =>
                                    m.IsRequired
                                        ? MethodItem(m) with
                                        {
                                            Detail = "required " + MethodItem(m).Detail,
                                        }
                                        : MethodItem(m)
                                )
                                .ToList()
                        )
                    );
                    break;
                case FunctionStmt function:
                    items.Add(FunctionItem(function, OutlineKind.Function));
                    break;
                case VarStmt variable when topLevel:
                    items.Add(VariableItem(variable));
                    break;
                case LetPatternStmt let when topLevel:
                    items.AddRange(
                        Bindings(let.Pattern)
                            .Select(name => Item(name, OutlineKind.Variable, "", default, []))
                    );
                    break;
            }
        }

        return items;
    }

    private OutlineItem ClassItem(ClassStmt @class)
    {
        Symbol? symbol = SymbolFor(@class.Name);
        List<OutlineItem> children = (symbol?.Fields ?? [])
            .Where(f => f.Declaration != null)
            .Select(f => new OutlineItem(
                f.Name,
                OutlineKind.Field,
                "",
                f.Declaration!.Line,
                f.Declaration.Column,
                f.Declaration.Line,
                f.Declaration.Line,
                []
            ))
            .Concat(SettersBesideGetters(@class.Methods).Select(MethodItem))
            .ToList();

        string detail = string.Join(
            " ",
            new[]
            {
                @class.Superclass is { } superclass ? $"< {superclass.Name.Lexeme}" : "",
                @class.Traits.Count == 0
                    ? ""
                    : "with "
                        + string.Join(
                            ", ",
                            @class.Traits.Select(t =>
                                t is GetExpr get ? get.Name.Lexeme : ((VariableExpr)t).Name.Lexeme
                            )
                        ),
            }.Where(part => part != "")
        );
        return Item(@class.Name, OutlineKind.Class, detail, @class.Span, children);
    }

    /// <summary>The methods in source order, except that a setter comes straight after its getter.</summary>
    private static IEnumerable<FunctionStmt> SettersBesideGetters(List<FunctionStmt> methods)
    {
        foreach (FunctionStmt method in methods)
        {
            if (method.IsSetter && methods.Exists(m => m.IsGetter && SameProperty(m, method)))
                continue;

            yield return method;
            if (method.IsGetter)
            {
                foreach (
                    FunctionStmt setter in methods.Where(m => m.IsSetter && SameProperty(m, method))
                )
                    yield return setter;
            }
        }

        static bool SameProperty(FunctionStmt a, FunctionStmt b) =>
            a.IsStatic == b.IsStatic && a.Name.Lexeme == b.Name.Lexeme;
    }

    /// <summary>A method, with "static" before its parameters, or "getter" in their place, or "setter" before them.</summary>
    private OutlineItem MethodItem(FunctionStmt method)
    {
        string detail =
            (method.IsStatic ? "static " : "")
            + (
                method.IsGetter ? "getter"
                : method.IsSetter ? "setter " + Parameters(method.Parameters)
                : Parameters(method.Parameters)
            );
        return Item(
            method.Name,
            OutlineKind.Method,
            detail,
            method.Span,
            OutlineOf(method.Body, topLevel: false)
        );
    }

    private OutlineItem FunctionItem(FunctionStmt function, OutlineKind kind) =>
        Item(
            function.Name,
            kind,
            Parameters(function.Parameters),
            function.Span,
            OutlineOf(function.Body, topLevel: false)
        );

    private OutlineItem VariableItem(VarStmt variable)
    {
        if (variable.Initializer is LambdaExpression lambda)
            return Item(
                variable.Name,
                OutlineKind.Function,
                Parameters(lambda.Parameters),
                lambda.Span,
                []
            );

        string detail = SymbolFor(variable.Name) is { } symbol
            ? TypeOfSymbol(symbol).Description ?? ""
            : "";
        return Item(variable.Name, OutlineKind.Variable, detail, default, []);
    }

    /// <summary>The names a pattern binds, in source order.</summary>
    private static IEnumerable<Token> Bindings(Pattern pattern) =>
        pattern switch
        {
            BindingPattern binding => [binding.Name],
            ListPattern list => list.Items.Append(list.Rest).OfType<Pattern>().SelectMany(Bindings),
            MapPattern map => map
                .Entries.Select(e => e.Value)
                .Append(map.Rest)
                .OfType<Pattern>()
                .SelectMany(Bindings),
            ClassPattern @class => (@class.Fields ?? []).Append(@class.Inner).SelectMany(Bindings),
            DefaultPattern withDefault => Bindings(withDefault.Inner),
            _ => [],
        };

    private static string Parameters(IEnumerable<Token> parameters) =>
        $"({string.Join(", ", parameters.Select(p => p.Lexeme))})";

    /// <param name="span">The body's extent; a default span means just the name's line.</param>
    private static OutlineItem Item(
        Token name,
        OutlineKind kind,
        string detail,
        SourceSpan span,
        IReadOnlyList<OutlineItem> children
    )
    {
        int start = span.StartLine > 0 ? Math.Min(span.StartLine, name.Line) : name.Line;
        int end = Math.Max(span.EndLine, name.Line);
        return new OutlineItem(
            name.Lexeme,
            kind,
            detail,
            name.Line,
            name.Column,
            start,
            end,
            children
        );
    }
}
