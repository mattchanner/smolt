using Smolt.Ast;
using Smolt.Parser;
using Smolt.Runtime;

namespace Smolt.Tooling;

/// <param name="Label">The call as it would be written, e.g. "area(width, height)".</param>
public record SignatureInfo(
    string Label,
    IReadOnlyList<string> Parameters,
    string? Documentation = null
);

/// <param name="Signatures">More than one for overloaded built-ins such as Math.round.</param>
/// <param name="ActiveSignature">The overload that fits the arguments typed so far.</param>
/// <param name="ActiveParameter">The 0-based argument the caret is in.</param>
public record SignatureHelp(
    IReadOnlyList<SignatureInfo> Signatures,
    int ActiveSignature,
    int ActiveParameter
);

/// <summary>A region the editor can fold: from a '{' to its '}', 1-based.</summary>
public record FoldingRange(int StartLine, int StartColumn, int EndLine, int EndColumn);

/// <param name="Locations">
/// Every occurrence to replace, by its <see cref="SourceLocation.Prefix"/> and the new name; empty
/// when there is an error.
/// </param>
/// <param name="Error">Why the rename can't be done, or null.</param>
public record RenameResult(IReadOnlyList<SourceLocation> Locations, string? Error)
{
    public static RenameResult Failed(string error) => new([], error);
}

public sealed partial class LanguageService
{
    // ---- Folding ----

    /// <summary>Every '{' ... '}' pair that spans more than one line, in source order. Unclosed braces don't fold.</summary>
    public IReadOnlyList<FoldingRange> GetFoldingRanges()
    {
        List<FoldingRange> ranges = [];
        Stack<Token> open = new();
        foreach (Token token in tokens)
        {
            if (token.Type == TokenType.LEFT_BRACE)
            {
                open.Push(token);
            }
            else if (
                token.Type == TokenType.RIGHT_BRACE
                && open.TryPop(out Token? start)
                && token.Line > start.Line
            )
            {
                ranges.Add(new FoldingRange(start.Line, start.Column, token.Line, token.Column));
            }
        }

        return ranges.OrderBy(r => r.StartLine).ThenBy(r => r.StartColumn).ToList();
    }

    // ---- Signature help ----

    /// <summary>The signature of the call the caret is inside, or null when it isn't in a call's arguments.</summary>
    /// <summary>
    /// The parameter the argument ending at <paramref name="last"/> names, as "timeout" in
    /// "f(x, timeout: 5": the argument after the last ',' outside brackets since the '('.
    /// </summary>
    private string? NamedArgumentAt(int paren, int last)
    {
        int start = paren + 1,
            depth = 0;
        for (int i = paren + 1; i <= last; i++)
        {
            switch (tokens[i].Type)
            {
                case TokenType.LEFT_PAREN or TokenType.LEFT_SQUARE or TokenType.LEFT_BRACE:
                    depth++;
                    break;
                case TokenType.RIGHT_PAREN or TokenType.RIGHT_SQUARE or TokenType.RIGHT_BRACE:
                    depth--;
                    break;
                case TokenType.COMMA when depth == 0:
                    start = i + 1;
                    break;
            }
        }

        return
            start + 1 <= last
            && tokens[start].Type == TokenType.IDENTIFIER
            && tokens[start + 1].Type == TokenType.COLON
            ? tokens[start].Lexeme
            : null;
    }

    public SignatureHelp? GetSignatureHelp(int line, int column)
    {
        int last = -1;
        for (
            int i = 0;
            i < tokens.Count
                && tokens[i].Type != TokenType.EOF
                && IsBefore(tokens[i], line, column);
            i++
        )
            last = i;

        int paren = UnclosedParen(last, out int argument);
        if (paren < 1)
            return null;

        Token callee = tokens[paren - 1];

        // "fun f(" and "if (" aren't calls; nor is a method's own declaration.
        if (
            callee.Type is not (TokenType.IDENTIFIER or TokenType.RIGHT_PAREN or TokenType.THIS)
            || paren >= 2 && tokens[paren - 2].Type == TokenType.FUN
            || callee.Type == TokenType.IDENTIFIER
                && ReferenceEquals(symbols.SymbolAt(callee)?.Declaration, callee)
        )
            return null;

        IReadOnlyList<SignatureInfo> signatures = SignaturesOf(ParseChain(paren - 1), callee);
        if (signatures.Count == 0)
            return null;

        // In "x |> f(a, |", x is the first argument, so the caret is one parameter further on.
        int chainStart = ChainStart(paren - 1);
        if (chainStart > 0 && tokens[chainStart - 1].Type == TokenType.PIPE)
            argument++;

        // In "f(x, timeout: |", the argument is for the parameter it names.
        if (NamedArgumentAt(paren, last) is { } named)
        {
            int withName = IndexOfFirst(signatures, s =>
                s.Parameters.Any(p => ParameterName(p) == named)
            );
            if (withName >= 0)
            {
                int position = signatures[withName]
                    .Parameters.ToList()
                    .FindIndex(p => ParameterName(p) == named);
                return new SignatureHelp(signatures, withName, position);
            }
        }

        int active = IndexOfFirst(signatures, s => s.Parameters.Count > argument);
        if (active < 0)
        {
            // Past the last parameter: a "...rest" parameter takes every argument from there on.
            active = signatures.Count - 1;
            IReadOnlyList<string> parameters = signatures[active].Parameters;
            if (parameters.Count > 0 && parameters[^1].StartsWith("...", StringComparison.Ordinal))
                argument = parameters.Count - 1;
        }

        return new SignatureHelp(signatures, active, argument);
    }

    /// <summary>
    /// Walks back from a token to the '(' that is still open there, counting the commas
    /// between them that separate arguments of that call.
    /// </summary>
    /// <returns>The index of the '(', or -1.</returns>
    private int UnclosedParen(int from, out int commas)
    {
        commas = 0;
        int depth = 0;
        for (int i = from; i >= 0; i--)
        {
            switch (tokens[i].Type)
            {
                case TokenType.RIGHT_PAREN or TokenType.RIGHT_SQUARE or TokenType.RIGHT_BRACE:
                    depth++;
                    break;
                case TokenType.LEFT_PAREN when depth == 0:
                    return i;
                case TokenType.LEFT_SQUARE
                or TokenType.LEFT_BRACE
                or TokenType.SEMICOLON when depth == 0:
                    return -1;
                case TokenType.LEFT_PAREN or TokenType.LEFT_SQUARE or TokenType.LEFT_BRACE:
                    depth--;
                    break;
                case TokenType.COMMA when depth == 0:
                    commas++;
                    break;
            }
        }

        return -1;
    }

    private IReadOnlyList<SignatureInfo> SignaturesOf(Expr? callee, Token name)
    {
        InferredType type = TypeOf(callee);
        switch (type.Kind)
        {
            case TypeKind.Class when type.Symbol!.Kind == SymbolKind.Enum:
                return [];

            case TypeKind.Class:
            {
                Symbol? init = ClassChain(type.Symbol!)
                    .SelectMany(c => c.Members)
                    .FirstOrDefault(m => m.Name == "init");
                IReadOnlyList<string> parameters = init?.Parameters ?? [];
                return
                [
                    new SignatureInfo(
                        Call(type.Symbol!.Name, parameters),
                        parameters,
                        DocFor(init?.Declaration) ?? DocFor(type.Symbol.Declaration)
                    ),
                ];
            }

            case TypeKind.Function:
                return
                [
                    new SignatureInfo(
                        Call(type.Symbol!.Name, type.Symbol.Parameters)
                            + Resolver.HintText(type.Symbol.Hint),
                        type.Symbol.Parameters,
                        DocFor(type.Symbol.Declaration)
                    ),
                ];

            case TypeKind.Lambda:
            {
                List<string> parameters = Resolver.ParameterNames(type.Lambda!);
                return
                [
                    new SignatureInfo(
                        Call(name.Lexeme, parameters) + Resolver.HintText(type.Lambda!.ReturnHint),
                        parameters
                    ),
                ];
            }
        }

        if (type is { Kind: TypeKind.HintedFunction, Hinted: { } hint })
        {
            List<string> inputs = hint.Inputs!.Select(i => i.Text).ToList();
            return
            [
                new SignatureInfo(
                    Call(name.Lexeme, inputs) + Resolver.HintText(hint.Result),
                    inputs
                ),
            ];
        }

        // Built-ins: module functions, standard library methods and global functions such as clock.
        if (callee != null && NativeCallee(callee, out _) is { } method)
            return method.Signatures.Select(s => ParseSignature(s, method.Documentation)).ToList();

        if (
            callee is VariableExpr variable
            && SymbolFor(variable.Name) == null
            && FindBuiltin(variable.Name.Lexeme) is { } builtin
            && builtin.Signature.Contains('(')
        )
            return [ParseSignature(builtin.Signature, builtin.Documentation)];

        return [];
    }

    private static string Call(string name, IEnumerable<string> parameters) =>
        $"{name}({string.Join(", ", parameters)})";

    /// <summary>Reads the parameter names from a signature such as "Math.round(a, digits)".</summary>
    private static SignatureInfo ParseSignature(string signature, string? documentation)
    {
        int open = signature.IndexOf('('),
            close = signature.LastIndexOf(')');
        string inside = open >= 0 && close > open ? signature[(open + 1)..close] : "";
        List<string> parameters = inside
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        return new SignatureInfo(signature, parameters, documentation);
    }

    private static int IndexOfFirst<T>(IReadOnlyList<T> items, Func<T, bool> predicate)
    {
        for (int i = 0; i < items.Count; i++)
        {
            if (predicate(items[i]))
                return i;
        }

        return -1;
    }

    // ---- References ----

    /// <summary>
    /// Every occurrence of the name at a position, declaration included, in source order.
    /// For a field or method, accesses count when their receiver is known to be an
    /// instance of the class (or a subclass); accesses on values of unknown type are missed.
    /// </summary>
    public IReadOnlyList<SourceLocation> FindReferences(int line, int column)
    {
        Symbol? symbol = SymbolAtPosition(line, column);
        return symbol == null ? [] : ReferencesOf(symbol);
    }

    private IReadOnlyList<SourceLocation> ReferencesOf(Symbol symbol)
    {
        IEnumerable<Token> found;
        bool imported = ServiceOf(symbol.Declaration) != this;
        if (
            symbol.Kind is SymbolKind.Method or SymbolKind.Field or SymbolKind.EnumMember
            || imported
        )
        {
            // A getter and its setter are one property: both declarations and every access.
            IEnumerable<Token> declarations =
                symbol.Owner is { } owner && (symbol.IsGetter || symbol.IsSetter)
                    ? owner.Members.Where(m => SameProperty(m, symbol)).Select(m => m.Declaration!)
                    : [symbol.Declaration!];
            found = symbols
                .MemberAccesses.Where(a =>
                    a.Name.Lexeme == symbol.Name
                    && MemberOf(MemberReceiverType(a.Name, 0), symbol.Name) is { } member
                    && SameProperty(member, symbol)
                )
                .Select(a => a.Name)
                .Concat(declarations);
        }
        else
        {
            found = symbols.ReferencesTo(symbol);
        }

        return found
            .Distinct(ReferenceEqualityComparer.Instance)
            .Cast<Token>()
            .OrderBy(t => t.Line)
            .ThenBy(t => t.Column)
            .Where(t => t.File != ErrorClass.File)
            .Select(LocationOf)
            .ToList();
    }

    // ---- Rename ----

    /// <summary>Works out every place to change to rename the name at a position, or why it can't be renamed.</summary>
    public RenameResult Rename(int line, int column, string newName)
    {
        if (
            newName.Length == 0
            || !(char.IsAsciiLetter(newName[0]) || newName[0] == '_')
            || !newName.All(IsIdentifierChar)
        )
            return RenameResult.Failed(
                $"'{newName}' isn't a valid name: use letters, digits and '_', not starting with a digit."
            );

        if (Scanner.Keywords.Contains(newName))
            return RenameResult.Failed($"'{newName}' is a keyword.");

        Token? token = TokenAt(line, column);
        if (token?.Type != TokenType.IDENTIFIER)
            return RenameResult.Failed("Put the caret on a name to rename it.");

        Symbol? symbol = SymbolAtPosition(line, column);
        if (symbol == null)
        {
            return RenameResult.Failed(
                FindBuiltin(token.Lexeme) != null
                    ? $"'{token.Lexeme}' is built-in, so it can't be renamed."
                    : $"'{token.Lexeme}' isn't declared anywhere this editor can see."
            );
        }

        if (symbol.Declaration?.File == ErrorClass.File)
            return RenameResult.Failed(
                $"'{symbol.Name}' is built-in, as part of Error, so it can't be renamed."
            );

        if (ServiceOf(symbol.Declaration) != this)
            return RenameResult.Failed(
                $"'{symbol.Name}' is declared in {Path.GetFileName(symbol.Declaration!.File)}; rename it there."
            );

        if (newName != symbol.Name && IsTaken(symbol, newName) is { } where)
            return RenameResult.Failed($"'{newName}' is already declared {where}.");

        // "{ name }" is a key too, which stays: "{ name: newName }".
        HashSet<(int, int)> shorthands = tokens
            .Where(symbols.IsShorthand)
            .Select(t => (t.Line, t.Column))
            .ToHashSet();
        return new RenameResult(
            ReferencesOf(symbol)
                .Select(l =>
                    l.File == null && shorthands.Contains((l.Line, l.Column))
                        ? l with
                        {
                            Prefix = $"{symbol.Name}: ",
                        }
                        : l
                )
                .ToList(),
            null
        );
    }

    /// <returns>Where the new name would clash, or null if it's free.</returns>
    private string? IsTaken(Symbol symbol, string newName)
    {
        if (symbol.Owner is { Kind: SymbolKind.Enum } enumSymbol)
            return enumSymbol.Members.Any(m => m.Name == newName) ? $"in enum {enumSymbol.Name}"
                : Library.ScriptEnumType.Find(newName) != null
                    ? $"for every enum ({enumSymbol.Name}.{newName}())"
                : null;

        if (symbol.Owner is { } owner)
            return (FindMember(owner, newName) ?? FindMember(owner, newName, onClass: true)) != null
                ? $"in class {owner.Name}"
                : null;

        SymbolScope? scope = symbols.ScopeOf(symbol);
        if (scope != null && scope.Symbols.Any(s => s.Name == newName))
            return scope.Kind == ScopeKind.Global ? "as a global" : "in the same scope";

        return null;
    }
}
