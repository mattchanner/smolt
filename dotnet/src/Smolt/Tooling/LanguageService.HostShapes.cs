using Smolt.Ast;
using Smolt.Parser;
using Smolt.Runtime;

namespace Smolt.Tooling;

/// <summary>
/// The keys of a map a script passes where the host takes a record or class: completion, hover
/// and a warning for a key the type has no place for. Worked out from the tokens, as signature
/// help is, so it works while the code around doesn't parse.
/// </summary>
public sealed partial class LanguageService
{
    /// <summary>
    /// The shape expected at a '{' opening a map literal, or after a token a value (a lambda, say)
    /// starts after: the host parameter of the call the value is an argument of, or the key's shape
    /// when it is the value of a key in a map that has one. Null when anything on the way is unknown.
    /// </summary>
    private HostShape? ShapeAt(int braceOrToken)
    {
        if (braceOrToken < 0 || braceOrToken >= tokens.Count)
            return null;

        return ShapeOfValueAt(
            tokens[braceOrToken].Type == TokenType.LEFT_BRACE ? braceOrToken : braceOrToken + 1
        );
    }

    /// <summary>
    /// The type of a lambda's parameter where the host expects a delegate: "(me, arena) => ..." as
    /// a key's value or an argument takes the delegate's parameter types in order. Unknown for any
    /// other parameter, or one past the delegate's.
    /// </summary>
    private InferredType CallbackParameterType(Symbol parameter)
    {
        if (parameter.Declaration is not { } name || IndexOf(name) is var at && at < 0)
            return InferredType.Unknown;

        // "...rest" collects what is left over as a list, never one delegate parameter.
        if (at > 0 && tokens[at - 1].Type == TokenType.ELLIPSIS)
            return InferredType.Unknown;

        // "m => ...": the lambda starts at the name. "(a, b) => ..." or "lambda (a, b) { ... }":
        // at its '(', or the word before it.
        int start;
        int index;
        if (at + 1 < tokens.Count && tokens[at + 1].Type == TokenType.ARROW)
        {
            start = at;
            index = 0;
        }
        else
        {
            start = EnclosingOpen(at - 1, out _, out index);
            if (start < 0 || tokens[start].Type != TokenType.LEFT_PAREN)
                return InferredType.Unknown;

            if (start > 0 && tokens[start - 1] is { Type: TokenType.IDENTIFIER, Lexeme: "lambda" })
                start--;
        }

        // A function's or method's '(' follows its name, so only a lambda's value position finds a shape.
        if (ShapeAt(start - 1) is { Callback: { } callback })
            return index < callback.Count && callback[index] is { } type
                ? new InferredType(TypeKind.Module, Module: type.Value)
                : InferredType.Unknown;

        // A script's own hint: "fun each(f: function(Order))", or "let f: function(Order) = o => ...".
        TypeHint? hint = HintAt(start);
        if (hint is { IsUnion: true })
            hint = hint.Options.Where(o => o.Inputs != null).ToList() is [var only] ? only : null;
        return TypeInHint(hint?.Inputs?.ElementAtOrDefault(index));
    }

    /// <summary>The hint of what a value starting at a token is given to: a parameter of a script's function, or a 'let'.</summary>
    private TypeHint? HintAt(int start)
    {
        if (start < 1)
            return null;

        if (tokens[start - 1].Type == TokenType.EQUAL)
            return AllSymbols(symbols.Global)
                .FirstOrDefault(s =>
                    s is { Hint: not null, Initializer: LambdaExpression lambda }
                    && ReferenceEquals(lambda.Keyword, tokens[start])
                )
                ?.Hint;

        int open = EnclosingOpen(start - 1, out int segment, out int index);
        if (
            open < 1
            || tokens[open].Type != TokenType.LEFT_PAREN
            || !IsCallParen(open)
            || ParseChain(open - 1) is not { } callee
        )
            return null;

        string? named = null;
        if (start == segment)
        {
            if (
                ChainStart(open - 1) is var chain and > 0
                && tokens[chain - 1].Type == TokenType.PIPE
            )
                index++;
        }
        else if (IsKeyed(segment, start))
            named = tokens[segment].Lexeme;
        else
            return null;

        InferredType type = TypeOf(callee);
        if (type is { Kind: TypeKind.HintedFunction, Hinted: { } hinted })
            return named == null ? hinted.Inputs!.ElementAtOrDefault(index) : null;

        IFunctionNode? function = type switch
        {
            { Kind: TypeKind.Lambda } => type.Lambda,
            { Kind: TypeKind.Function } => type.Symbol!.Function,
            { Kind: TypeKind.Class, Symbol: { } made } => ServiceOf(made.Declaration)
                .FindMember(made, "init")
                ?.Function,
            _ => null,
        };
        if (function == null)
            return null;
        if (named != null)
            index = function.Parameters.FindIndex(p => p.Lexeme == named);
        return index < 0 ? null : function.ParameterHints.ElementAtOrDefault(index);
    }

    /// <summary>The shape expected for a value whose first token is at <paramref name="start"/>.</summary>
    private HostShape? ShapeOfValueAt(int start)
    {
        // Only a value that starts an argument or follows a key is looked for, so each walk back
        // stops at the call or map around it.
        if (
            start < 1
            || start > tokens.Count
            || tokens[start - 1].Type
                is not (TokenType.LEFT_PAREN or TokenType.COMMA or TokenType.COLON)
        )
            return null;

        int open = EnclosingOpen(start - 1, out int segment, out int commas);
        if (open < 0)
            return null;

        if (tokens[open].Type == TokenType.LEFT_BRACE)
            return IsKeyed(segment, start) && ShapeOfValueAt(open) is { } map
                ? KeyShape(map, segment)
                : null;

        return ArgumentShape(open, segment, commas, start, certain: false);
    }

    /// <summary>True when the value at <paramref name="start"/> follows "key:" at the start of its part.</summary>
    private bool IsKeyed(int segment, int start) =>
        start == segment + 2
        && tokens[segment + 1].Type == TokenType.COLON
        && KeyName(tokens[segment]) != null;

    /// <summary>The shape of the key written at <paramref name="segment"/> in a map of a known shape.</summary>
    private HostShape? KeyShape(HostShape map, int segment)
    {
        string key = KeyName(tokens[segment])!;
        return map
            .Keys.FirstOrDefault(k =>
                string.Equals(k.Name, key, StringComparison.OrdinalIgnoreCase)
            )
            ?.Shape;
    }

    /// <summary>
    /// The host parameter a value starting at <paramref name="start"/> is given to, when
    /// <paramref name="open"/> is a call's '(' and the value is a whole argument or a named one.
    /// With <paramref name="certain"/>, a method's receiver must be certainly of its type, as a
    /// warning needs; otherwise the best guess will do.
    /// </summary>
    private HostShape? ArgumentShape(int open, int segment, int commas, int start, bool certain)
    {
        if (tokens[open].Type != TokenType.LEFT_PAREN || open < 1 || !IsCallParen(open))
            return null;

        if (ParseChain(open - 1) is not { } callee)
            return null;

        NativeMethod? method =
            certain && callee is GetExpr get
                ? NativeMember(NativeTypeOf(KnownTypeOf(get.Object)), get.Name.Lexeme)
                : NativeCallee(callee, out _);
        if (method == null)
            return null;

        int index;
        if (start == segment)
        {
            // In "x |> f(a, ...)", x is the first argument.
            index = commas;
            int chainStart = ChainStart(open - 1);
            if (chainStart > 0 && tokens[chainStart - 1].Type == TokenType.PIPE)
                index++;
        }
        else if (IsKeyed(segment, start) && tokens[segment].Type == TokenType.IDENTIFIER)
            index = ParameterIndex(method, tokens[segment].Lexeme);
        else
            return null;

        return index >= 0 && index < method.Parameters.Count ? method.Parameters[index] : null;
    }

    /// <summary>Where the parameter a named argument names comes in the method's signatures, or -1.</summary>
    private static int ParameterIndex(NativeMethod method, string name)
    {
        foreach (string signature in method.Signatures)
        {
            int index = ParseSignature(signature, null)
                .Parameters.ToList()
                .FindIndex(p =>
                    string.Equals(ParameterName(p), name, StringComparison.OrdinalIgnoreCase)
                );
            if (index >= 0)
                return index;
        }

        return -1;
    }

    /// <summary>
    /// Walks back from a token to the bracket still open there, noting where the comma-separated
    /// part holding the token starts and how many commas come before it.
    /// </summary>
    /// <returns>The index of the '(', '[' or '{', or -1 (a ';' outside brackets comes first).</returns>
    private int EnclosingOpen(int from, out int segment, out int commas)
    {
        segment = -1;
        commas = 0;
        int depth = 0;
        for (int i = from; i >= 0; i--)
        {
            switch (tokens[i].Type)
            {
                case TokenType.RIGHT_PAREN or TokenType.RIGHT_SQUARE or TokenType.RIGHT_BRACE:
                    depth++;
                    break;
                case TokenType.LEFT_PAREN
                or TokenType.LEFT_SQUARE
                or TokenType.LEFT_BRACE when depth == 0:
                    if (segment < 0)
                        segment = i + 1;
                    return i;
                case TokenType.LEFT_PAREN or TokenType.LEFT_SQUARE or TokenType.LEFT_BRACE:
                    depth--;
                    break;
                case TokenType.COMMA when depth == 0:
                    if (segment < 0)
                        segment = i + 1;
                    commas++;
                    break;
                case TokenType.SEMICOLON when depth == 0:
                    return -1;
            }
        }

        return -1;
    }

    /// <summary>A key as written before a ':': a name, or the text of a string.</summary>
    private static string? KeyName(Token token) =>
        token.Type switch
        {
            TokenType.IDENTIFIER => token.Lexeme,
            TokenType.STRING => token.Literal?.AsString(),
            _ => null,
        };

    /// <summary>The tokens of the keys written in the map literal a '{' opens: names or strings before a ':', and names alone, "{ name }".</summary>
    private IEnumerable<Token> KeyTokens(int brace)
    {
        int depth = 0;
        bool segmentStart = true;
        for (int i = brace + 1; i < tokens.Count && tokens[i].Type != TokenType.EOF; i++)
        {
            Token token = tokens[i];
            if (
                depth == 0
                && segmentStart
                && i + 1 < tokens.Count
                && (
                    tokens[i + 1].Type == TokenType.COLON
                    || token.Type == TokenType.IDENTIFIER
                        && tokens[i + 1].Type is TokenType.COMMA or TokenType.RIGHT_BRACE
                )
                && KeyName(token) != null
            )
                yield return token;

            segmentStart = false;
            switch (token.Type)
            {
                case TokenType.LEFT_PAREN or TokenType.LEFT_SQUARE or TokenType.LEFT_BRACE:
                    depth++;
                    break;
                case TokenType.RIGHT_PAREN or TokenType.RIGHT_SQUARE or TokenType.RIGHT_BRACE:
                    if (--depth < 0)
                        yield break;
                    break;
                case TokenType.COMMA when depth == 0:
                    segmentStart = true;
                    break;
                case TokenType.SEMICOLON when depth == 0:
                    yield break;
            }
        }
    }

    /// <summary>The shape of the map whose key position the token at <paramref name="index"/> starts, or null.</summary>
    private HostShape? KeyedShape(int index, out int brace)
    {
        brace = EnclosingOpen(index - 1, out int segment, out _);
        return
            brace >= 0
            && segment == index
            && tokens[brace].Type == TokenType.LEFT_BRACE
            && ShapeAt(brace) is { Keys.Count: > 0 } shape
            ? shape
            : null;
    }

    /// <summary>
    /// The keys still to write, when the word starting at a column is where a key of a map with a
    /// known shape goes; null anywhere else.
    /// </summary>
    private IReadOnlyList<CompletionItem>? HostKeyCompletions(int line, int wordStartColumn)
    {
        int next = 0;
        while (
            next < tokens.Count
            && tokens[next].Type != TokenType.EOF
            && IsBefore(tokens[next], line, wordStartColumn)
        )
            next++;

        if (next == 0 || KeyedShape(next, out int brace) is not { } shape)
            return null;

        HashSet<string> written = new(
            KeyTokens(brace).Select(t => KeyName(t)!),
            StringComparer.OrdinalIgnoreCase
        );
        return shape
            .Keys.Where(k => !written.Contains(k.Name))
            .Select(k => new CompletionItem(
                k.Name,
                CompletionKind.Constant,
                KeyTitle(k),
                KeyDocumentation(k, shape)
            ))
            .ToList();
    }

    /// <summary>What hover says about a key of a map with a known shape, or null for any other token.</summary>
    private HoverInfo? HostKeyHover(Token token)
    {
        int index = IndexOf(token);
        if (
            index < 0
            || index + 1 >= tokens.Count
            || tokens[index + 1].Type != TokenType.COLON
            || KeyName(token) is not { } name
            || KeyedShape(index, out _) is not { } shape
            || shape.Keys.FirstOrDefault(k =>
                string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase)
            )
                is not { } key
        )
            return null;

        return new HoverInfo(KeyTitle(key), KeyDocumentation(key, shape));
    }

    private static string KeyTitle(HostKey key) => $"{key.Name}: {key.TypeText}";

    private static string KeyDocumentation(HostKey key, HostShape shape)
    {
        string what = $"{(key.Required ? "A required" : "An optional")} key of {shape.TypeName}.";
        return key.Documentation.Length > 0 ? $"{key.Documentation}\n\n{what}" : what;
    }

    /// <summary>A bracket still open in <see cref="UnknownHostKeys"/>'s pass.</summary>
    private sealed class OpenBracket(int index, HostShape? shape)
    {
        public int Index { get; } = index;
        public HostShape? Shape { get; } = shape;
        public int Segment { get; set; } = index + 1;
        public int Commas { get; set; }
    }

    /// <summary>
    /// A warning for each key of a map passed to the host that its type has no place for. One pass
    /// forward with the open brackets on a stack, so a large literal costs no more than its length;
    /// a method's receiver must certainly be of its type, so a guess never warns.
    /// </summary>
    private IEnumerable<Diagnostic> UnknownHostKeys()
    {
        Stack<OpenBracket> open = new();
        for (int i = 0; i < tokens.Count; i++)
        {
            switch (tokens[i].Type)
            {
                case TokenType.LEFT_PAREN or TokenType.LEFT_SQUARE or TokenType.LEFT_BRACE:
                {
                    HostShape? shape =
                        tokens[i].Type == TokenType.LEFT_BRACE
                        && i > 0
                        && tokens[i - 1].Type
                            is TokenType.LEFT_PAREN
                                or TokenType.COMMA
                                or TokenType.COLON
                        && open.TryPeek(out OpenBracket? outer)
                            ? tokens[outer.Index].Type == TokenType.LEFT_BRACE
                                ? outer.Shape is { } map && IsKeyed(outer.Segment, i)
                                    ? KeyShape(map, outer.Segment)
                                    : null
                                : ArgumentShape(outer.Index, outer.Segment, outer.Commas, i, true)
                            : null;
                    if (shape is { Keys.Count: > 0 })
                    {
                        foreach (Diagnostic unknown in UnknownKeys(i, shape))
                            yield return unknown;
                    }

                    open.Push(new OpenBracket(i, shape));
                    break;
                }

                case TokenType.RIGHT_PAREN
                or TokenType.RIGHT_SQUARE
                or TokenType.RIGHT_BRACE:
                    open.TryPop(out _);
                    break;

                case TokenType.COMMA when open.TryPeek(out OpenBracket? top):
                    top.Commas++;
                    top.Segment = i + 1;
                    break;
            }
        }
    }

    /// <summary>A warning for each key written in the map a '{' opens that its shape doesn't have.</summary>
    private IEnumerable<Diagnostic> UnknownKeys(int brace, HostShape shape)
    {
        foreach (Token key in KeyTokens(brace))
        {
            string name = KeyName(key)!;
            if (!shape.Takes(name))
                yield return new Diagnostic(
                    DiagnosticKind.Semantic,
                    key.Line,
                    key.Column,
                    key.Lexeme.Length,
                    shape.UnknownKeyMessage(name)
                )
                {
                    IsWarning = true,
                };
        }
    }
}
