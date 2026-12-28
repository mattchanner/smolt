using Smolt.Ast;
using Smolt.Parser;

namespace Smolt.Tooling;

public enum InlayHintKind
{
    /// <summary>": number" after a 'let' name.</summary>
    Type,

    /// <summary>"x: " before an argument.</summary>
    Parameter,
}

/// <summary>Text the editor shows in the code without it being there: a 1-based position and what to show.</summary>
public record InlayHint(int Line, int Column, string Label, InlayHintKind Kind);

public sealed partial class LanguageService
{
    /// <summary>
    /// Hints for the lines from <paramref name="startLine"/> to <paramref name="endLine"/>, in
    /// source order: the type a 'let' without a hint was inferred to hold, unless its value
    /// makes that plain, and the parameter name before each argument that is a literal, for
    /// calls that take more than one argument and names longer than a letter.
    /// </summary>
    public IReadOnlyList<InlayHint> GetInlayHints(int startLine = 1, int endLine = int.MaxValue)
    {
        List<InlayHint> hints = [];
        AddTypeHints(symbols.Global, startLine, endLine, hints);
        AddParameterHints(startLine, endLine, hints);
        return hints.OrderBy(h => h.Line).ThenBy(h => h.Column).ToList();
    }

    // ---- Types ----

    private void AddTypeHints(SymbolScope scope, int startLine, int endLine, List<InlayHint> hints)
    {
        foreach (Symbol symbol in scope.Symbols)
        {
            if (
                symbol
                    is {
                        Kind: SymbolKind.Variable,
                        Hint: null,
                        Initializer: { } initializer,
                        Declaration: { } name
                    }
                && name.Line >= startLine
                && name.Line <= endLine
                && !SaysItsType(initializer)
                && TypeLabel(TypeOfSymbol(symbol)) is { } label
            )
                hints.Add(
                    new InlayHint(
                        name.Line,
                        name.Column + name.Lexeme.Length,
                        ": " + label,
                        InlayHintKind.Type
                    )
                );
        }

        foreach (SymbolScope child in scope.Children)
            AddTypeHints(child, startLine, endLine, hints);
    }

    private static string? TypeLabel(InferredType type) =>
        type.Kind == TypeKind.Instance ? type.Symbol!.Name : type.Description;

    /// <summary>A value whose type can be seen at a glance: a literal, a string with ${}, a lambda, a constructor call or an enum member.</summary>
    private bool SaysItsType(Expr value) =>
        value switch
        {
            LiteralExpr or ListExpr or MapExpr or LambdaExpression => true,
            GetExpr get => TypeOf(get.Object)
                is { Kind: TypeKind.Class, Symbol.Kind: SymbolKind.Enum },
            BinaryExpr { Operator.Type: TokenType.PLUS } plus => SaysItsType(plus.Left)
                && TypeOf(plus.Left).Kind == TypeKind.String,
            CallExpr call => TypeOf(call.Callee).Kind == TypeKind.Class,
            GroupingExpr grouping => SaysItsType(grouping.Expression),
            _ => false,
        };

    // ---- Parameter names ----

    private void AddParameterHints(int startLine, int endLine, List<InlayHint> hints)
    {
        for (int paren = 1; paren < tokens.Count; paren++)
        {
            Token open = tokens[paren];
            if (open.Type != TokenType.LEFT_PAREN || open.Line > endLine || !IsCallParen(paren))
                continue;

            List<(int Start, int End)> arguments = ArgumentsOf(paren);
            if (
                !arguments.Any(a =>
                    IsLiteralArgument(a.Start, a.End)
                    && tokens[a.Start].Line >= startLine
                    && tokens[a.Start].Line <= endLine
                )
            )
                continue;

            int chainStart = ChainStart(paren - 1);
            int piped = chainStart > 0 && tokens[chainStart - 1].Type == TokenType.PIPE ? 1 : 0;
            IReadOnlyList<SignatureInfo> signatures = SignaturesOf(
                ParseChain(paren - 1),
                tokens[paren - 1]
            );
            SignatureInfo? signature = signatures
                .Where(s => s.Parameters.Count >= arguments.Count + piped)
                .OrderBy(s => s.Parameters.Count)
                .FirstOrDefault()
                ?? signatures.LastOrDefault();
            // With one parameter the call says what its argument is, as in xs.join(", ") or File.read("a.txt").
            if (signature == null || signatures.All(s => s.Parameters.Count <= 1))
                continue;

            for (int i = 0; i < arguments.Count; i++)
            {
                var (start, end) = arguments[i];
                if (
                    tokens[start].Type == TokenType.ELLIPSIS
                    || i + piped >= signature.Parameters.Count
                )
                    break;

                string parameter = signature.Parameters[i + piped];
                if (parameter.StartsWith("...", StringComparison.Ordinal))
                    break;

                // A one-letter name, such as Math.max's a and b, tells the reader nothing.
                string name = ParameterName(parameter);
                Token first = tokens[start];
                if (
                    name.Length > 1
                    && IsLiteralArgument(start, end)
                    && first.Line >= startLine
                    && first.Line <= endLine
                )
                    hints.Add(
                        new InlayHint(
                            first.Line,
                            first.Column,
                            name + ": ",
                            InlayHintKind.Parameter
                        )
                    );
            }
        }
    }

    /// <summary>True for the '(' of a call, as signature help sees it: not "fun f(", "if (" or a method's own declaration.</summary>
    private bool IsCallParen(int paren)
    {
        Token callee = tokens[paren - 1];
        return callee.Type is TokenType.IDENTIFIER or TokenType.RIGHT_PAREN or TokenType.THIS
            && !(paren >= 2 && tokens[paren - 2].Type == TokenType.FUN)
            && !(
                callee.Type == TokenType.IDENTIFIER
                && ReferenceEquals(symbols.SymbolAt(callee)?.Declaration, callee)
            );
    }

    /// <summary>The token ranges of a call's arguments, first and last index inclusive; empty when the call isn't closed.</summary>
    private List<(int Start, int End)> ArgumentsOf(int paren)
    {
        List<(int, int)> arguments = [];
        int depth = 0,
            start = paren + 1;
        for (int i = paren + 1; i < tokens.Count && tokens[i].Type != TokenType.EOF; i++)
        {
            switch (tokens[i].Type)
            {
                case TokenType.LEFT_PAREN or TokenType.LEFT_SQUARE or TokenType.LEFT_BRACE:
                    depth++;
                    break;
                case TokenType.RIGHT_PAREN when depth == 0:
                    if (i > start)
                        arguments.Add((start, i - 1));
                    return arguments;
                case TokenType.RIGHT_PAREN or TokenType.RIGHT_SQUARE or TokenType.RIGHT_BRACE:
                    if (--depth < 0)
                        return [];
                    break;
                case TokenType.COMMA when depth == 0:
                    arguments.Add((start, i - 1));
                    start = i + 1;
                    break;
                case TokenType.SEMICOLON when depth == 0:
                    return [];
            }
        }

        return [];
    }

    /// <summary>A number, string, true, false or nil, or a negative number.</summary>
    private bool IsLiteralArgument(int start, int end)
    {
        if (start < end && tokens[start].Type == TokenType.MINUS)
            start++;

        return start == end
            && tokens[start].Type
                is TokenType.NUMBER
                    or TokenType.STRING
                    or TokenType.TRUE
                    or TokenType.FALSE
                    or TokenType.NIL;
    }

    /// <summary>
    /// "by" from a parameter as signatures show it: "by", "by: number" or "by = 1"; empty for one
    /// that unpacks its value, "{ width, height }", which has no name.
    /// </summary>
    private static string ParameterName(string parameter)
    {
        if (parameter.StartsWith('{') || parameter.StartsWith('['))
            return "";

        int end = parameter.IndexOfAny([':', '=', ' ']);
        return end < 0 ? parameter : parameter[..end];
    }
}
