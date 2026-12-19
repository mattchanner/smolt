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

    /// <summary>The shape expected for a value whose first token is at <paramref name="start"/>.</summary>
    private HostShape? ShapeOfValueAt(int start)
    {
        int open = EnclosingOpen(start - 1, out int segment, out int commas);
        if (open < 0)
            return null;

        bool keyed =
            start == segment + 2
            && tokens[segment + 1].Type == TokenType.COLON
            && KeyName(tokens[segment]) != null;

        if (tokens[open].Type == TokenType.LEFT_BRACE)
        {
            if (!keyed || ShapeOfValueAt(open) is not { } map)
                return null;

            string key = KeyName(tokens[segment])!;
            return map
                .Keys.FirstOrDefault(k =>
                    string.Equals(k.Name, key, StringComparison.OrdinalIgnoreCase)
                )
                ?.Shape;
        }

        if (tokens[open].Type != TokenType.LEFT_PAREN || open < 1 || !IsCallParen(open))
            return null;

        if (ParseChain(open - 1) is not { } callee || NativeCallee(callee, out _) is not { } method)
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
        else if (keyed && tokens[segment].Type == TokenType.IDENTIFIER)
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
                .FindIndex(p => ParameterName(p) == name);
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

    /// <summary>The tokens of the keys written in the map literal a '{' opens: names or strings before a ':'.</summary>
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
                && tokens[i + 1].Type == TokenType.COLON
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

    /// <summary>A warning for each key of a map passed to the host that its type has no place for.</summary>
    private IEnumerable<Diagnostic> UnknownHostKeys()
    {
        for (int i = 1; i < tokens.Count; i++)
        {
            if (
                tokens[i].Type != TokenType.LEFT_BRACE
                || tokens[i - 1].Type
                    is not (TokenType.LEFT_PAREN or TokenType.COMMA or TokenType.COLON)
                || ShapeAt(i) is not { Keys.Count: > 0 } shape
            )
                continue;

            foreach (Token key in KeyTokens(i))
            {
                string name = KeyName(key)!;
                if (
                    !shape.Keys.Any(k =>
                        string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase)
                    )
                )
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
}
