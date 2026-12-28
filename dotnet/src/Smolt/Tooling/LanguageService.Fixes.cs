using System.Text.RegularExpressions;
using Smolt.Ast;
using Smolt.Parser;
using Smolt.Runtime;

namespace Smolt.Tooling;

/// <summary>A change to the source: replaces Length characters at a 1-based position with NewText.</summary>
public record TextEdit(int Line, int Column, int Length, string NewText);

/// <summary>A change the editor can make to fix a problem, such as adding a missing ';'.</summary>
public record CodeFix(string Title, IReadOnlyList<TextEdit> Edits);

public sealed partial class LanguageService
{
    private const int MaxSuggestions = 3;

    private static readonly Regex Undeclared = new(
        "^'(?<name>[A-Za-z_][A-Za-z0-9_]*)' isn't declared anywhere\\.$"
    );
    private static readonly Regex MissingMember = new(
        "^The module '(?<module>[A-Za-z_][A-Za-z0-9_]*)' has no '(?<name>[A-Za-z_][A-Za-z0-9_]*)'\\.$"
    );
    private static readonly Regex MissingCloser = new("^Expect '(?<closer>[;)\\]])'");

    // Interpreter.MissingTraitMethod: "Money doesn't have compare(other), which Comparable needs."
    private static readonly Regex MissingTraitMethod = new(
        @"^\w+ doesn't have (?<method>\w+\(.*\)(: .+)?), which \w+ needs\.$",
        RegexOptions.Compiled
    );

    /// <summary>
    /// Adds an empty method to the class at the diagnostic, just before its closing '}', indented
    /// as its members are; a class with no body gets nothing.
    /// </summary>
    private IReadOnlyList<CodeFix> AddTraitMethod(Diagnostic diagnostic, string signature)
    {
        ClassStmt? @class = ClassesIn(Analysis.Statements)
            .FirstOrDefault(c =>
                c.Name.Line == diagnostic.Line && c.Name.Column == diagnostic.Column
            );
        if (@class == null || @class.Span.EndLine > lines.Length)
            return [];

        string last = lines[@class.Span.EndLine - 1];
        int brace = @class.Span.EndColumn - 1;
        if (brace < 0 || brace >= last.Length || last[brace] != '}')
            return [];

        string classIndent = new(
            lines[@class.Name.Line - 1].TakeWhile(char.IsWhiteSpace).ToArray()
        );
        string indent = classIndent + new string(' ', Formatter.IndentSize);
        string name = signature[..signature.IndexOf('(')];
        string method = $"{indent}{signature} {{\n{indent}}}\n";

        // "class A with T { }" on one line: the body opens on lines of its own.
        bool oneLine = @class.Span.EndLine == @class.Name.Line;
        string text = oneLine ? $"\n{method}{classIndent}" : method;
        return
        [
            new CodeFix(
                $"Add {name} to {@class.Name.Lexeme}",
                [
                    oneLine
                        ? new TextEdit(@class.Span.EndLine, brace + 1, 0, text)
                        : new TextEdit(@class.Span.EndLine, 1, 0, text),
                ]
            ),
        ];
    }

    private static readonly Regex MissingEnumMember = new(
        "^(?<enum>[A-Za-z_][A-Za-z0-9_]*) has no member '(?<name>[A-Za-z_][A-Za-z0-9_]*)'\\.$"
    );
    private static readonly Regex MethodNamedKey = new(
        "^'(?<name>[A-Za-z_][A-Za-z0-9_]*)' is a Map member; set the key with "
    );

    // ---- Names that aren't declared ----

    /// <summary>
    /// Names used but never declared, which would fail when they run, and members an imported
    /// file doesn't have. Only for a script that parses, since skipped code would look undeclared;
    /// an old "print x" counts as parsing, as the parser reads it as a call and skips nothing.
    /// </summary>
    public IReadOnlyList<Diagnostic> GetNameDiagnostics()
    {
        if (
            Analysis.Diagnostics.Any(d =>
                d.Kind == DiagnosticKind.Syntax
                && !d.IsWarning
                && d.Message is not (OldFormPrint.Message or OldFormLambda.Message)
            )
        )
            return [];

        List<Diagnostic> found = [];
        HashSet<Token> hostTypeHints = HostTypeHintNames();
        for (int i = 0; i < tokens.Count; i++)
        {
            Token token = tokens[i];
            if (
                !IsVariableNameToken(i)
                || symbols.SymbolAt(token) != null
                || FindBuiltin(token.Lexeme) != null
                || hostTypeHints.Contains(token)
            )
                continue;

            // A standard built-in the host left out is reported as the script would be told when it runs.
            found.Add(
                new Diagnostic(
                    DiagnosticKind.Semantic,
                    token.Line,
                    token.Column,
                    token.Lexeme.Length,
                    Builtins.Find(token.Lexeme) != null
                        ? $"'{token.Lexeme}' isn't available to this script."
                        : $"'{token.Lexeme}' isn't declared anywhere."
                )
            );
        }

        foreach (MemberAccess access in symbols.MemberAccesses)
        {
            if (
                access.ViaBase
                || TypeOf(access.Object) is not { Kind: TypeKind.Import } module
                || ImportedService(module.Symbol!) == null
                || MemberOf(module, access.Name.Lexeme) != null
            )
                continue;

            bool hidden =
                SmoltModule.IsPrivate(access.Name.Lexeme)
                && ImportedService(module.Symbol!)!
                    .symbols.Global.Symbols.Any(s => s.Name == access.Name.Lexeme);
            found.Add(
                new Diagnostic(
                    DiagnosticKind.Semantic,
                    access.Name.Line,
                    access.Name.Column,
                    access.Name.Lexeme.Length,
                    hidden
                        ? SmoltModule.PrivateMessage(access.Name.Lexeme, module.Symbol!.Name)
                        : $"The module '{module.Symbol!.Name}' has no '{access.Name.Lexeme}'."
                )
            );
        }

        found.AddRange(MissingEnumMembers());
        found.AddRange(MissingTraitMethods());

        // A hint that names something declared, but not a class. One that names nothing is reported above.
        foreach (TypeHint hint in symbols.ClassHints)
        {
            InferredType type = TypeOf(hint.Type);
            if (
                type.Kind is TypeKind.Unknown or TypeKind.Class
                || HostTypeOfHint(hint) != null
                || NamespaceTypeOfHint(hint) != null
            )
                continue;

            Token last = hint.Type is GetExpr get ? get.Name : ((VariableExpr)hint.Type).Name;
            found.Add(
                new Diagnostic(
                    DiagnosticKind.Semantic,
                    last.Line,
                    last.Column,
                    last.Lexeme.Length,
                    $"'{hint.Text}' isn't a type: use {string.Join(", ", TypeHint.BuiltinNames)} or a class."
                )
            );
        }

        found.AddRange(ReadOnlyAssignments());
        found.AddRange(PrivateAccesses());
        found.AddRange(MethodNamedKeys());
        found.AddRange(UnknownHostKeys());
        found.AddRange(HintDiagnostics());
        found.AddRange(UncoveredEnumMembers());
        found.AddRange(UnusedNames());
        found.AddRange(UnreachableCode());

        return found.OrderBy(d => d.Line).ThenBy(d => d.Column).ToList();
    }

    /// <summary>The names in type hints that are host types, which name no variable.</summary>
    private HashSet<Token> HostTypeHintNames() =>
        new(
            symbols
                .ClassHints.Where(h => h.Type is VariableExpr && HostTypeOfHint(h) != null)
                .Select(h => ((VariableExpr)h.Type).Name),
            ReferenceEqualityComparer.Instance
        );

    /// <summary>
    /// Whether the token at an index may be a use of a variable, as opposed to a member name, a
    /// contextual keyword, a label, an argument name, a map key or a type hint's built-in name.
    /// </summary>
    private bool IsVariableNameToken(int i)
    {
        Token token = tokens[i];
        return token.Type == TokenType.IDENTIFIER
            && !IsMemberName(i)
            && !IsImportAs(i)
            && !symbols.IsSetKeyword(token)
            && !symbols.IsEnumKeyword(token)
            && !symbols.IsDataKeyword(token)
            && !symbols.IsTraitKeyword(token)
            && !symbols.IsUsingKeyword(token)
            && !symbols.IsLabel(token)
            && !symbols.IsArgumentName(token)
            && !Analysis.OldFormLambdas.Any(l => l.Lambda == token)
            && token.Lexeme != "_"
            && !symbols.IsBuiltinHint(token)
            && !symbols.IsMapKey(token);
    }

    /// <summary>
    /// Map keys named like a Map method, which '.' can't read because the method wins: keys set
    /// on a map with '[...]' (a warning), or with '.' (an error when it runs). Keys a map literal
    /// writes are warned about by the Resolver.
    /// </summary>
    private IEnumerable<Diagnostic> MethodNamedKeys()
    {
        // Keys a map literal writes are the Resolver's to report, so a run says so too.

        foreach (IndexSetExpr write in symbols.IndexWrites)
        {
            if (
                write.Index is not LiteralExpr { Value: { IsStr: true } key }
                || !Library.Map.Has(key.GetString())
                || TypeOf(write.Object).Kind != TypeKind.Map
            )
                continue;

            int at = IndexOf(write.Bracket) + 1;
            if (at > 0 && at < tokens.Count && tokens[at].Type == TokenType.STRING)
                yield return new Diagnostic(
                    DiagnosticKind.Semantic,
                    tokens[at].Line,
                    tokens[at].Column,
                    tokens[at].Lexeme.Length,
                    MethodNamedKeyMessage(key.GetString())
                )
                {
                    IsWarning = true,
                };
        }

        foreach (MemberAccess access in symbols.MemberAccesses)
        {
            string name = access.Name.Lexeme;
            if (
                access.IsWrite
                && Library.Map.Has(name)
                && TypeOf(access.Object).Kind == TypeKind.Map
            )
                yield return new Diagnostic(
                    DiagnosticKind.Semantic,
                    access.Name.Line,
                    access.Name.Column,
                    name.Length,
                    $"'{name}' is a Map member; set the key with [\"{name}\"]."
                );
        }
    }

    /// <summary>
    /// Assignments to a getter that has no setter, or to a .NET object's read-only property, when
    /// the receiver's type is known. An error, not a warning: the assignment fails every time it
    /// runs, as 'm.count = ...' on a map does.
    /// </summary>
    private IEnumerable<Diagnostic> ReadOnlyAssignments()
    {
        foreach (MemberAccess access in symbols.MemberAccesses)
        {
            if (!(access.IsWrite || access.IsUpdate))
                continue;

            Token name = access.Name;
            InferredType receiver = MemberReceiverType(name, IndexOf(name));
            if (MemberOf(receiver, name.Lexeme, write: true) is { IsGetter: true })
                yield return new Diagnostic(
                    DiagnosticKind.Semantic,
                    name.Line,
                    name.Column,
                    name.Lexeme.Length,
                    $"'{name.Lexeme}' has a getter but no setter."
                );
            // A .NET object's property with no public setter, when the object's type is known.
            else if (
                NativeTypeOf(receiver) is { ClrType: not null } native
                && native.FindProperty(name.Lexeme) is { Set: null }
            )
                yield return new Diagnostic(
                    DiagnosticKind.Semantic,
                    name.Line,
                    name.Column,
                    name.Lexeme.Length,
                    Interpreter.NotSettable(native, name.Lexeme)
                );
        }
    }

    /// <summary>'a._balance' outside Account: a private member, when the receiver's class is certain.</summary>
    private IEnumerable<Diagnostic> PrivateAccesses()
    {
        foreach (MemberAccess access in symbols.MemberAccesses)
        {
            Token name = access.Name;
            if (
                access.ViaBase
                || !Interpreter.IsPrivateName(name.Lexeme)
                || KnownTypeOf(access.Object)
                    is not {
                        Kind: TypeKind.Instance or TypeKind.Class,
                        Symbol: { Kind: SymbolKind.Class } owner
                    }
                || MayUsePrivate(owner, name)
            )
                continue;

            yield return new Diagnostic(
                DiagnosticKind.Semantic,
                name.Line,
                name.Column,
                name.Lexeme.Length,
                Interpreter.PrivateMember(name.Lexeme, owner.Name)
            );
        }
    }

    /// <summary>'Status.Shiped': a member the enum doesn't have, which fails every time it runs.</summary>
    /// <summary>
    /// Each class without a method that a trait it takes requires, reported at the class's name
    /// with the runtime's message, which <see cref="GetFixes"/> recognises to add the method.
    /// </summary>
    private IEnumerable<Diagnostic> MissingTraitMethods()
    {
        foreach (ClassStmt @class in ClassesIn(Analysis.Statements))
        {
            if (@class.Traits.Count == 0 || symbols.SymbolAt(@class.Name) is not { } classSymbol)
                continue;

            HashSet<string> has = MembersOf(classSymbol)
                .Where(m => m.Kind == SymbolKind.Method && !m.IsRequired)
                .Select(m => m.Name)
                .ToHashSet();
            foreach (Symbol trait in TraitsOf(classSymbol))
            {
                foreach (Symbol required in trait.Members.Where(m => m.IsRequired))
                {
                    if (has.Contains(required.Name) || required.Function is not FunctionStmt method)
                        continue;

                    yield return new Diagnostic(
                        DiagnosticKind.Semantic,
                        @class.Name.Line,
                        @class.Name.Column,
                        @class.Name.Lexeme.Length,
                        Interpreter.MissingTraitMethod(@class.Name.Lexeme, method, trait.Name)
                    );
                }
            }
        }
    }

    /// <summary>The classes declared in statements, including those inside blocks and functions.</summary>
    private static IEnumerable<ClassStmt> ClassesIn(IEnumerable<Stmt> statements)
    {
        foreach (Stmt statement in statements)
        {
            switch (statement)
            {
                case ClassStmt @class:
                    yield return @class;
                    break;
                case BlockStmt block:
                    foreach (ClassStmt inner in ClassesIn(block.Statements))
                        yield return inner;
                    break;
                case FunctionStmt function:
                    foreach (ClassStmt inner in ClassesIn(function.Body))
                        yield return inner;
                    break;
            }
        }
    }

    private IEnumerable<Diagnostic> MissingEnumMembers()
    {
        foreach (MemberAccess access in symbols.MemberAccesses)
        {
            string name = access.Name.Lexeme;
            if (
                access.ViaBase
                || TypeOf(access.Object)
                    is not { Kind: TypeKind.Class, Symbol: { Kind: SymbolKind.Enum } enumSymbol }
                || enumSymbol.Members.Any(m => m.Name == name)
                || Library.ScriptEnumType.Find(name) != null
            )
                continue;

            yield return new Diagnostic(
                DiagnosticKind.Semantic,
                access.Name.Line,
                access.Name.Column,
                name.Length,
                $"{enumSymbol.Name} has no member '{name}'."
            );
        }
    }

    /// <summary>
    /// A match expression over a value known to be an enum member, whose arms leave a member out
    /// and have nothing that fits any value ('_', a name, or the enum's class pattern): the value
    /// left out is a runtime error. A warning, since the value might never be the one left out.
    /// </summary>
    private IEnumerable<Diagnostic> UncoveredEnumMembers()
    {
        foreach (MatchExpr match in symbols.MatchExpressions)
        {
            if (
                KnownTypeOf(match.Subject)
                is not { Kind: TypeKind.EnumValue, Symbol: { } enumSymbol }
            )
                continue;

            HashSet<string> covered = [];
            bool coversAll = false;
            foreach (MatchArm arm in match.Arms.Where(a => a.Guard == null))
            {
                foreach (
                    Pattern pattern in arm.Pattern is AlternativesPattern several
                        ? several.Alternatives
                        : [arm.Pattern]
                )
                    switch (pattern)
                    {
                        case WildcardPattern or BindingPattern:
                        case ClassPattern @class when TypeOf(@class.Type).Symbol == enumSymbol:
                            coversAll = true;
                            break;
                        case ValuePattern value
                            when TypeOf(value.Value.Object) is { Kind: TypeKind.Class } type
                                && type.Symbol == enumSymbol:
                            covered.Add(value.Value.Name.Lexeme);
                            break;
                    }
            }

            List<string> missing = enumSymbol
                .Members.Select(m => m.Name)
                .Where(n => !covered.Contains(n))
                .ToList();
            if (coversAll || missing.Count == 0)
                continue;

            string names = string.Join(", ", missing.Select(n => $"{enumSymbol.Name}.{n}"));
            Token keyword = match.Keyword;
            yield return new Diagnostic(
                DiagnosticKind.Semantic,
                keyword.Line,
                keyword.Column,
                keyword.Lexeme.Length,
                $"This match doesn't cover {names}: add {(missing.Count == 1 ? "an arm for it" : "arms for them")}, or '_'."
            )
            {
                IsWarning = true,
            };
        }
    }

    private static string MethodNamedKeyMessage(string key) => Resolver.MethodNamedKeyMessage(key);

    /// <summary>
    /// The 'as' in 'import "file" as name', and the 'dotnet' and 'as' in 'import dotnet "Namespace" as name',
    /// which are plain identifiers to the scanner.
    /// </summary>
    private bool IsImportAs(int index) =>
        index >= 1 && tokens[index].Lexeme == "dotnet" && tokens[index - 1].Type == TokenType.IMPORT
        || index >= 2
            && tokens[index].Lexeme == "as"
            && tokens[index - 1].Type == TokenType.STRING
            && (tokens[index - 2].Type == TokenType.IMPORT || IsImportAs(index - 2));

    // ---- Fixes ----

    /// <summary>The fixes the editor can offer for a problem in this script; empty when there are none.</summary>
    public IReadOnlyList<CodeFix> GetFixes(Diagnostic diagnostic)
    {
        if (diagnostic.File != null || diagnostic.Line < 1 || diagnostic.Line > lines.Length)
            return [];

        string message = diagnostic.Message;

        if (Undeclared.Match(message) is { Success: true } undeclared)
        {
            IEnumerable<string> candidates = VisibleSymbols(diagnostic.Line, diagnostic.Column)
                .Select(s => s.Name)
                .Concat(natives.Select(b => b.Name));
            return Renames(diagnostic, undeclared.Groups["name"].Value, candidates);
        }

        if (MissingTraitMethod.Match(message) is { Success: true } missing)
            return AddTraitMethod(diagnostic, missing.Groups["method"].Value);

        if (
            MissingMember.Match(message) is { Success: true } member
            && symbols.MemberAccesses.FirstOrDefault(a =>
                a.Name.Line == diagnostic.Line && a.Name.Column == diagnostic.Column
            )
                is { } access
            && TypeOf(access.Object) is { Kind: TypeKind.Import } module
        )
        {
            return Renames(
                diagnostic,
                member.Groups["name"].Value,
                ModuleMembers(module.Symbol!).Select(s => s.Name)
            );
        }

        if (
            MissingEnumMember.Match(message) is { Success: true } enumMember
            && symbols.MemberAccesses.FirstOrDefault(a =>
                a.Name.Line == diagnostic.Line && a.Name.Column == diagnostic.Column
            )
                is { } enumAccess
            && TypeOf(enumAccess.Object)
                is { Kind: TypeKind.Class, Symbol: { Kind: SymbolKind.Enum } enumSymbol }
        )
        {
            return Renames(
                diagnostic,
                enumMember.Groups["name"].Value,
                enumSymbol.Members.Select(m => m.Name)
            );
        }

        if (
            MissingCloser.Match(message) is { Success: true } closer
            && InsertAfterPrevious(diagnostic) is { } edit
        )
        {
            string text = closer.Groups["closer"].Value;
            return [new CodeFix($"Add '{text}'", [edit with { NewText = text }])];
        }

        // "m.keys = 1" sets the key "keys" with an index instead.
        if (
            MethodNamedKey.Match(message) is { Success: true } method
            && TokenAt(diagnostic.Line, diagnostic.Column) is { } nameToken
            && IndexOf(nameToken) is var nameIndex
            && nameIndex > 0
            && tokens[nameIndex - 1].Type == TokenType.DOT
        )
        {
            Token dot = tokens[nameIndex - 1];
            string name = method.Groups["name"].Value;
            int length = nameToken.Column + nameToken.Lexeme.Length - dot.Column;
            return
            [
                new CodeFix(
                    $"Use [\"{name}\"]",
                    [new TextEdit(dot.Line, dot.Column, length, $"[\"{name}\"]")]
                ),
            ];
        }

        // "print x", from before print was a function: "print(x)".
        if (
            message == OldFormPrint.Message
            && Analysis.OldFormPrints.FirstOrDefault(p =>
                p.Print.Line == diagnostic.Line && p.Print.Column == diagnostic.Column
            )
                is { } print
        )
        {
            int afterName = print.Print.Column + print.Print.Lexeme.Length;
            (int endLine, int endColumn) = print.End;
            return
            [
                new CodeFix(
                    "Write print(...)",
                    [
                        new TextEdit(
                            print.Print.Line,
                            afterName,
                            print.First.Column - afterName,
                            "("
                        ),
                        new TextEdit(endLine, endColumn, 0, ")"),
                    ]
                ),
            ];
        }

        // "lambda (x) {", from before arrows were the only way: "(x) => {".
        if (
            message == OldFormLambda.Message
            && Analysis.OldFormLambdas.FirstOrDefault(l =>
                l.Lambda.Line == diagnostic.Line && l.Lambda.Column == diagnostic.Column
            )
                is { } lambda
        )
        {
            List<TextEdit> edits = [new TextEdit(lambda.Brace.Line, lambda.Brace.Column, 0, "=> ")];
            if (lambda.Open.Line == lambda.Lambda.Line)
                edits.Insert(
                    0,
                    new TextEdit(
                        lambda.Lambda.Line,
                        lambda.Lambda.Column,
                        lambda.Open.Column - lambda.Lambda.Column,
                        ""
                    )
                );
            return [new CodeFix("Write an arrow function", edits)];
        }
        // "not x", "x not in xs", "x is not T": "!x", "!(x in xs)", "!(x is T)".
        if (
            message.StartsWith(WrongNot.MessageStart, StringComparison.Ordinal)
            && Analysis.WrongNots.FirstOrDefault(n =>
                n.Not.Line == diagnostic.Line && n.Not.Column == diagnostic.Column
            )
                is { } wrong
        )
        {
            Token after = tokens[IndexOf(wrong.Not) + 1];
            int gap =
                after.Line == wrong.Not.Line
                    ? after.Column - wrong.Not.Column
                    : wrong.Not.Lexeme.Length;
            bool leads = wrong.First == after;
            List<TextEdit> edits = [];
            if (!leads)
                edits.Add(new TextEdit(wrong.First.Line, wrong.First.Column, 0, wrong.Before));
            edits.Add(
                new TextEdit(wrong.Not.Line, wrong.Not.Column, gap, leads ? wrong.Before : "")
            );
            if (wrong.Bracketed)
            {
                (int endLine, int endColumn) = OldFormPrint.EndOf(wrong.Last);
                edits.Add(new TextEdit(endLine, endColumn, 0, ")"));
            }
            return [new CodeFix("Write '!'", edits)];
        }

        if (message.StartsWith("Expect a matching '}'", StringComparison.Ordinal))
            return [new CodeFix("Add the missing '}'", [ClosingBrace(diagnostic)])];

        if (message == "Methods don't start with 'fun'.")
        {
            string line = lines[diagnostic.Line - 1];
            int end = diagnostic.Column - 1 + diagnostic.Length;
            while (end < line.Length && line[end] == ' ')
                end++;

            return
            [
                new CodeFix(
                    "Remove 'fun'",
                    [
                        new TextEdit(
                            diagnostic.Line,
                            diagnostic.Column,
                            end - (diagnostic.Column - 1),
                            ""
                        ),
                    ]
                ),
            ];
        }

        return [];
    }

    /// <summary>"Change to 'x'" for each name close to the misspelt one, closest first.</summary>
    private static IReadOnlyList<CodeFix> Renames(
        Diagnostic diagnostic,
        string name,
        IEnumerable<string> candidates
    ) =>
        candidates
            .Distinct()
            .Where(c => c != name)
            .Select(c =>
                (Name: c, Distance: Distance(name.ToLowerInvariant(), c.ToLowerInvariant()))
            )
            .Where(c => c.Distance <= Math.Max(1, (name.Length + 1) / 3))
            .OrderBy(c => c.Distance)
            .ThenBy(c => c.Name, StringComparer.Ordinal)
            .Take(MaxSuggestions)
            .Select(c => new CodeFix(
                $"Change to '{c.Name}'",
                [new TextEdit(diagnostic.Line, diagnostic.Column, diagnostic.Length, c.Name)]
            ))
            .ToList();

    /// <summary>
    /// An insertion just after the last token before the problem: where a missing ';', ')' or ']'
    /// goes. An error reported "after 'x'" is already at that token.
    /// </summary>
    private TextEdit? InsertAfterPrevious(Diagnostic diagnostic)
    {
        if (diagnostic.Where.StartsWith(" after ", StringComparison.Ordinal))
            return new TextEdit(diagnostic.Line, diagnostic.Column + diagnostic.Length, 0, "");

        Token? previous = tokens.LastOrDefault(t =>
            t.Type != TokenType.EOF
            && (
                t.Line < diagnostic.Line
                || t.Line == diagnostic.Line && t.Column < diagnostic.Column
            )
        );
        return previous == null
            ? null
            : new TextEdit(previous.Line, previous.Column + previous.Lexeme.Length, 0, "");
    }

    /// <summary>
    /// A '}' for an unclosed '{', on its own line after the block: the last line before one that
    /// is indented no further than the line the '{' is on, as the parser assumed.
    /// </summary>
    private TextEdit ClosingBrace(Diagnostic diagnostic)
    {
        string openLine = lines[diagnostic.Line - 1];
        string indent = openLine[..(openLine.Length - openLine.TrimStart().Length)];

        int last = diagnostic.Line;
        for (int line = diagnostic.Line + 1; line <= lines.Length; line++)
        {
            string text = lines[line - 1];
            if (text.Trim().Length == 0)
                continue;

            if (text.Length - text.TrimStart().Length <= indent.Length)
                break;

            last = line;
        }

        return new TextEdit(last, lines[last - 1].Length + 1, 0, "\n" + indent + "}");
    }

    /// <summary>Edit distance, counting a swap of two neighbouring letters as one edit.</summary>
    private static int Distance(string a, string b)
    {
        int[,] d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++)
            d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++)
            d[0, j] = j;

        for (int i = 1; i <= a.Length; i++)
        {
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(
                    Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1),
                    d[i - 1, j - 1] + cost
                );
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        }

        return d[a.Length, b.Length];
    }
}
