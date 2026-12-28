using Smolt.Ast;
using Smolt.Parser;

namespace Smolt.Tooling;

// Warnings about code that does nothing: names never used and statements never reached.
public sealed partial class LanguageService
{
    /// <summary>
    /// A 'let' or 'const' in a function or block, or an import, that nothing mentions again. Globals are left
    /// out, as another file or the host may read them, and so are names that are there for their
    /// place: parameters, loop variables, unpacked items, and any name starting with '_'.
    /// </summary>
    private IEnumerable<Diagnostic> UnusedNames()
    {
        HashSet<Symbol> used = [];
        foreach (Token token in tokens)
        {
            if (symbols.SymbolAt(token) is { } symbol && symbol.Declaration != token)
                used.Add(symbol);
        }

        // An import with a problem has that to fix first.
        HashSet<int> brokenImports = [.. GetImportDiagnostics().Select(d => d.Line)];
        foreach (Symbol symbol in AllSymbols(symbols.Global))
        {
            bool import = symbol.Kind == SymbolKind.Module;
            if (
                symbol.Declaration is not { } name
                || name.Lexeme.StartsWith('_')
                || used.Contains(symbol)
                || import && brokenImports.Contains(name.Line)
                || !import && (symbol.IsGlobal || !IsLetStatement(symbol))
            )
                continue;

            yield return Unnecessary(
                name.Line,
                name.Column,
                name.Lexeme.Length,
                import
                    ? $"'{symbol.Name}' isn't used in this file."
                    : $"'{symbol.Name}' is never used."
            );
        }
    }

    /// <summary>"let x = 1" as a statement: not in "for (let" or "using (let".</summary>
    private bool IsLetStatement(Symbol symbol) =>
        symbol is { Kind: SymbolKind.Variable, Initializer: not null }
        && IndexOf(symbol.Declaration!) is var at and > 0
        && tokens[at - 1].Type == TokenType.VAR
        && (at < 2 || tokens[at - 2].Type != TokenType.LEFT_PAREN);

    /// <summary>The first statement after each return, throw, break or continue in the same block.</summary>
    private IEnumerable<Diagnostic> UnreachableCode()
    {
        foreach ((Token jump, Stmt after) in symbols.Unreachable)
        {
            // On the jump's own line, what follows its ';'.
            int start = IndexOf(jump);
            if (after.Line == jump.Line)
                start = NextIndex(start, t => t.Type == TokenType.SEMICOLON) + 1;
            start = NextIndex(Math.Max(start, 0), t => t.Line == after.Line);
            if (start < 0)
                continue;

            int end = start;
            while (
                end + 1 < tokens.Count
                && tokens[end + 1].Line == after.Line
                && tokens[end + 1].Type
                    is not (TokenType.EOF or TokenType.SEMICOLON or TokenType.RIGHT_BRACE)
            )
                end++;
            Token first = tokens[start],
                last = tokens[end];
            yield return Unnecessary(
                first.Line,
                first.Column,
                last.Column + last.Lexeme.Length - first.Column,
                "This code never runs."
            );
        }
    }

    private int NextIndex(int from, Func<Token, bool> predicate)
    {
        for (int i = from; i < tokens.Count; i++)
        {
            if (predicate(tokens[i]))
                return i;
        }

        return -1;
    }

    private static Diagnostic Unnecessary(int line, int column, int length, string message) =>
        new(DiagnosticKind.Semantic, line, column, length, message)
        {
            IsWarning = true,
            IsUnnecessary = true,
        };
}
