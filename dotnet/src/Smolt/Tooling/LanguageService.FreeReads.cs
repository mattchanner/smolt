using Smolt.Ast;
using Smolt.Parser;
using Smolt.Runtime;

namespace Smolt.Tooling;

public sealed partial class LanguageService
{
    /// <summary>
    /// The names the script reads without declaring them, in source order, one per read, with the
    /// members read on each up to the first call or index. Plain assignments, map keys, argument
    /// names and names in strings aren't reads; '+=' and '++' are. Nothing is run. A script with
    /// syntax errors has none, since skipped code would hide reads.
    /// </summary>
    public IReadOnlyList<FreeRead> GetFreeReads()
    {
        if (
            Analysis.Diagnostics.Any(d =>
                d.Kind == DiagnosticKind.Syntax
                && !d.IsWarning
                && d.Message is not (OldFormPrint.Message or OldFormLambda.Message)
            )
        )
            return [];

        // The member read on a variable, and the member read on the member a name token names.
        Dictionary<Token, MemberAccess> onVariable = new(ReferenceEqualityComparer.Instance);
        Dictionary<Token, MemberAccess> onMember = new(ReferenceEqualityComparer.Instance);
        foreach (MemberAccess access in symbols.MemberAccesses.Where(a => !a.ViaBase))
        {
            if (access.Object is VariableExpr variable)
                onVariable[variable.Name] = access;
            else if (access.Object is GetExpr get)
                onMember[get.Name] = access;
        }

        HashSet<Token> hostTypeHints = HostTypeHintNames();
        List<FreeRead> reads = [];
        for (int i = 0; i < tokens.Count; i++)
        {
            Token token = tokens[i];
            if (
                !IsVariableNameToken(i)
                || symbols.SymbolAt(token) != null
                || hostTypeHints.Contains(token)
                || (i + 1 < tokens.Count && tokens[i + 1].Type == TokenType.EQUAL)
            )
                continue;

            List<string> path = [];
            MemberAccess? step = onVariable.GetValueOrDefault(token);
            while (step is { IsWrite: false })
            {
                path.Add(step.Name.Lexeme);
                step = onMember.GetValueOrDefault(step.Name);
            }

            Builtin? native = FindBuiltin(token.Lexeme);
            reads.Add(
                new FreeRead(
                    token.Lexeme,
                    path,
                    native == null ? FreeReadKind.Undeclared
                        : Builtins.All.Contains(native) ? FreeReadKind.Builtin
                        : FreeReadKind.Host,
                    token.Line,
                    token.Column
                )
            );
        }

        return reads;
    }
}
