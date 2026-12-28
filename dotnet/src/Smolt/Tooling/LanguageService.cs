using System.Globalization;
using Smolt.Ast;
using Smolt.Parser;
using Smolt.Runtime;

namespace Smolt.Tooling;

public enum CompletionKind
{
    Keyword,
    Variable,
    Parameter,
    Function,
    Class,
    Method,
    Field,
    Constant,
    Builtin,
}

/// <param name="Detail">A one-line description, e.g. "fun fib(n)".</param>
public record CompletionItem(
    string Label,
    CompletionKind Kind,
    string Detail,
    string? Documentation = null
)
{
    /// <summary>
    /// Sorts the items as <see cref="LanguageService.GetCompletions"/> lists them (an enum's values
    /// in order, then its methods), for an editor that sorts by text: compare ordinally.
    /// </summary>
    public string? SortText { get; init; }

    /// <summary>
    /// What to insert in place of the label, as an LSP snippet: "total($0)" for a function that
    /// takes arguments, where "$0" is where the caret goes, and "now()" for one that takes none.
    /// Null to insert the label, as for everything but functions and methods, and where a call's
    /// parentheses would be wrong: before a '(' and after '|>'. It never has other placeholders,
    /// so an editor without snippets can remove the "$0" and put the caret there.
    /// </summary>
    public string? InsertText { get; init; }
}

/// <param name="ReplaceStartColumn">Where the word being completed starts; a chosen item replaces the text from here to the caret.</param>
/// <param name="IsMemberCompletion">True after a '.', when the items are members of the value on the left.</param>
public record CompletionResult(
    IReadOnlyList<CompletionItem> Items,
    int ReplaceStartColumn,
    bool IsMemberCompletion
)
{
    public static CompletionResult None(int column) => new([], column, false);
}

/// <param name="Title">What the token is, e.g. "fun fib(n)".</param>
/// <param name="Documentation">More detail, e.g. where it was declared.</param>
public record HoverInfo(string Title, string? Documentation);

/// <summary>
/// A variable read at a place in the code, as a paused debugger can look it up: its name, then
/// the fields after it ("p.name" is ["p", "name"]).
/// </summary>
/// <param name="IsGlobal">Whether the first name is a global variable rather than a local one.</param>
/// <param name="Function">The function (or lambda) the code is in; null at the top level of the file.</param>
public sealed record ValueReference(
    IReadOnlyList<string> Path,
    bool IsGlobal,
    SymbolScope? Function
)
{
    /// <summary>The reference as written, such as "p.name".</summary>
    public string Text => string.Join('.', Path);
}

/// <summary>A 1-based position and length in the source.</summary>
public record SourceLocation(int Line, int Column, int Length)
{
    /// <summary>The full path of the imported file the position is in; null for the script itself.</summary>
    public string? File { get; init; }

    /// <summary>
    /// For a rename: text to write before the new name, "name: " where "{ name }" is a map's key as
    /// well as the variable renamed. Empty anywhere else.
    /// </summary>
    public string Prefix { get; init; } = "";
}

/// <summary>
/// Answers editor questions about a script — completions, hover text, definitions, signature
/// help, references and renames — from one analysis of its text. Positions are 1-based lines
/// and columns. For completion and signature help, the column is the caret position (before
/// that character); for the others, it is the character under the pointer or caret.
/// </summary>
public sealed partial class LanguageService
{
    private readonly string[] lines;
    private readonly IReadOnlyList<Token> tokens;
    private readonly SymbolTable symbols;
    private readonly Dictionary<int, Comment> ownLineComments = new();

    // The script's own path, for finding the files it imports, and the analyses of those files.
    private readonly string? filePath;
    private readonly ImportedFiles imports;

    // The built-ins the script can use: the standard ones, or those of the host running it.
    private readonly IReadOnlyList<Builtin> natives;

    // What this file's tokens carry as their File: null for the script being edited.
    private readonly string? ownFile;

    /// <param name="filePath">Where the script is saved, so imports can be found; null if it isn't.</param>
    /// <param name="imports">Shared analyses of imported files; a new set, read from disk, when null.</param>
    /// <param name="natives">The built-ins the script can use; those of <paramref name="imports"/> when null.</param>
    public LanguageService(
        string source,
        AnalysisResult analysis,
        string? filePath = null,
        ImportedFiles? imports = null,
        IReadOnlyList<Builtin>? natives = null
    )
    {
        Analysis = analysis;
        this.filePath = filePath;
        this.imports = imports ?? new ImportedFiles(natives: natives);
        this.natives = natives ?? this.imports.Natives;
        ownFile = analysis.Tokens.FirstOrDefault()?.File;
        lines = source.Replace("\r\n", "\n").Split('\n');
        tokens = analysis.Tokens;
        symbols = analysis.Symbols
            ?? throw new ArgumentException("Analysis has no symbol table.", nameof(analysis));

        foreach (Comment comment in analysis.Comments)
        {
            if (comment.OwnLine)
                ownLineComments[comment.EndLine] = comment;
        }
    }

    public static LanguageService Create(
        string source,
        string? filePath = null,
        ImportedFiles? imports = null
    ) => new(source, SmoltLang.Analyze(source), filePath, imports);

    public AnalysisResult Analysis { get; }

    /// <summary>The built-ins the script can use: the standard ones, or those of the host running it.</summary>
    public IReadOnlyList<Builtin> Natives => natives;

    private Builtin? FindBuiltin(string name) => natives.FirstOrDefault(b => b.Name == name);

    // ---- Tokens ----

    /// <summary>The token covering the character at a position, if any.</summary>
    public Token? TokenAt(int line, int column)
    {
        foreach (Token token in tokens)
        {
            if (
                token.Line == line
                && column >= token.Column
                && column < token.Column + token.Lexeme.Length
                && token.Type != TokenType.EOF
            )
                return token;

            if (token.Line > line)
                break;
        }

        return null;
    }

    private int IndexOf(Token token) => IndexWhere(t => ReferenceEquals(t, token));

    private int IndexWhere(Func<Token, bool> predicate)
    {
        for (int i = 0; i < tokens.Count; i++)
        {
            if (predicate(tokens[i]))
                return i;
        }

        return -1;
    }

    /// <summary>True when the token at an index is the name in 'object.name' or 'base.name'.</summary>
    private bool IsMemberName(int index) => index > 0 && IsDot(tokens[index - 1].Type);

    /// <summary>"." or the "?." of optional chaining.</summary>
    internal static bool IsDot(TokenType type) => type is TokenType.DOT or TokenType.QUESTION_DOT;

    private SourceLocation LocationOf(Token token) =>
        new(token.Line, token.Column, token.Lexeme.Length)
        {
            File = token.File == ownFile ? null : token.File,
        };

    // ---- Imports ----

    /// <summary>The service for the file a token came from: this one, or that of an imported file.</summary>
    private LanguageService ServiceOf(Token? token) =>
        token?.File is not { } file || file == ownFile ? this
        : file == ErrorClass.File ? ErrorService.Value
        : imports.ServiceFor(file) ?? this;

    /// <summary>The class a script's own errors inherit from when they name Error, as if it were in a file of its own.</summary>
    private static readonly Lazy<LanguageService> ErrorService = new(() =>
        new LanguageService(
            ErrorClass.Source,
            SmoltLang.Analyze(ErrorClass.Source, ErrorClass.File)
        )
    );

    private static Symbol ErrorSymbol =>
        ErrorService.Value.symbols.Global.Symbols.Single(s => s.Kind == SymbolKind.Class);

    /// <summary>
    /// The full path of the file an import names, found as it is when the script runs; null if
    /// it can't be found, names a path relative to this file and this file isn't saved, or is
    /// outside the folder the locator confines imports to.
    /// </summary>
    private string? ImportedPath(string written) =>
        imports.Find(written, Path.GetDirectoryName(filePath)) is { } path
        && (imports.Scripts?.Read(path) != null || imports.Locator.Allows(path))
            ? path
            : null;

    /// <summary>The full path a module name was imported from, or null.</summary>
    private string? ImportedPathOf(Symbol module) =>
        module.ImportPath is { } written
            ? ServiceOf(module.Declaration).ImportedPath(written)
            : null;

    /// <summary>The service for the script a module name was imported from, or null if it can't be read.</summary>
    private LanguageService? ImportedService(Symbol module) =>
        ImportedPathOf(module) is { } path && !ModuleLocator.IsAssembly(path)
            ? imports.ServiceFor(path)
            : null;

    /// <summary>The module a name was imported as from a .NET assembly, or null.</summary>
    private NativeType? ImportedAssembly(Symbol module) =>
        ImportedPathOf(module) is { } path && ModuleLocator.IsAssembly(path)
            ? imports.AssemblyModule(path).Module
            : null;

    /// <summary>The .NET namespace a name was imported as with 'import dotnet', or null.</summary>
    private NativeType? ImportedNamespace(Symbol module) =>
        module.DotNetNamespace is { } name ? imports.Namespace(name).Module : null;

    /// <summary>The globals another file declares, as its module's members, leaving out private names.</summary>
    private IEnumerable<Symbol> ModuleMembers(Symbol module) =>
        ImportedService(module)
            ?.symbols.Global.Symbols.Where(s => !SmoltModule.IsPrivate(s.Name))
            .DistinctBy(s => s.Name)
        ?? [];

    /// <summary>
    /// Problems with the script's imports that only show when the files are read: a file that
    /// can't be found, or one with errors of its own. Empty when the script isn't saved.
    /// </summary>
    public IReadOnlyList<Diagnostic> GetImportDiagnostics()
    {
        List<Diagnostic> found = [];
        foreach (ImportStmt import in Analysis.Statements.OfType<ImportStmt>())
        {
            if (import.Path.Literal?.AsString() is not { } written)
                continue;

            // What the host refuses comes first, as when the script runs.
            string? problem = ImportRefusal.Of(
                imports.Policy,
                written,
                import.DotNet != null,
                filePath == null ? null : ImportedPath(written)
            ) ?? ImportProblem(import, written);
            if (problem != null)
            {
                found.Add(
                    new Diagnostic(
                        DiagnosticKind.Semantic,
                        import.Path.Line,
                        import.Path.Column,
                        import.Path.Lexeme.Length,
                        problem,
                        $" at {import.Path.Lexeme}"
                    )
                );
            }
        }

        return found;
    }

    /// <summary>Why an import the host allows can't be used, or null; null too for a script that isn't saved, which can't find files.</summary>
    private string? ImportProblem(ImportStmt import, string written)
    {
        if (import.DotNet != null)
            return imports.Namespace(written).Problem;
        if (filePath == null && imports.Scripts?.PathOf(written) == null)
            return null;
        if (
            imports.Scripts?.PathOf(written) == null
            && imports.Find(written, Path.GetDirectoryName(filePath)) is { } outside
            && !imports.Locator.Allows(outside)
        )
            return ModuleLocator.Outside(written);
        if (ImportedPath(written) is not { } path)
            return $"Can't find '{written}'.";
        if (ModuleLocator.IsAssembly(path))
            return imports.AssemblyModule(path).Problem;

        return imports.ServiceFor(path) is not { } service ? $"Can't find '{written}'."
            : service.Analysis.HasErrors ? $"'{written}' has errors, so it can't be imported."
            : null;
    }

    // ---- Completion ----

    public CompletionResult GetCompletions(int line, int column)
    {
        if (line < 1 || line > lines.Length)
            return CompletionResult.None(column);

        string text = lines[line - 1];
        int caret = Math.Clamp(column - 1, 0, text.Length);

        if (IsInStringOrComment(text, caret))
            return CompletionResult.None(column);

        int wordStart = caret;
        while (wordStart > 0 && IsIdentifierChar(text[wordStart - 1]))
            wordStart--;

        int replaceStartColumn = wordStart + 1;

        // The '.' is at 0-based index wordStart - 1, which is 1-based column wordStart.
        bool member = wordStart > 0 && text[wordStart - 1] == '.';
        IReadOnlyList<CompletionItem> items = member
            ? MemberCompletions(line, wordStart)
            : HostKeyCompletions(line, replaceStartColumn)
                ?? ScopeCompletions(line, column, replaceStartColumn);
        bool calls = !IsCalledAlready(text, caret) && !IsPiped(text, wordStart);
        return new CompletionResult(
            items
                .Select(
                    (item, i) =>
                        item with
                        {
                            SortText = i.ToString("D4", CultureInfo.InvariantCulture),
                            InsertText = calls ? item.InsertText : null,
                        }
                )
                .ToList(),
            replaceStartColumn,
            member
        );
    }

    /// <summary>"name(" or "name()": what a function's completion inserts, as an LSP snippet with the caret inside when it takes arguments.</summary>
    private static string CallText(string name, bool takesArguments) =>
        takesArguments ? name + "($0)" : name + "()";

    private static string? CallText(Symbol symbol) =>
        symbol.Kind is SymbolKind.Function or SymbolKind.Method
        && !symbol.IsGetter
        && !symbol.IsSetter
            ? CallText(symbol.Name, symbol.Parameters.Count > 0)
            : null;

    private static string CallText(NativeMethod method) =>
        CallText(method.Name, method.IsVariadic || method.ArgumentCounts.Any(c => c > 0));

    /// <summary>Whether the word at the caret is already followed by a '(': completing it changes the name of a call.</summary>
    private static bool IsCalledAlready(string text, int caret)
    {
        int i = caret;
        while (i < text.Length && IsIdentifierChar(text[i]))
            i++;
        while (i < text.Length && text[i] == ' ')
            i++;
        return i < text.Length && text[i] == '(';
    }

    /// <summary>Whether the word (or the chain it ends, "Math.abs") comes after a '|>', which calls it without parentheses.</summary>
    private static bool IsPiped(string text, int wordStart)
    {
        int i = wordStart;
        while (i > 0 && (IsIdentifierChar(text[i - 1]) || text[i - 1] == '.' || text[i - 1] == '?'))
            i--;
        while (i > 0 && text[i - 1] == ' ')
            i--;
        return i >= 2 && text[i - 2] == '|' && text[i - 1] == '>';
    }

    private static bool IsIdentifierChar(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    /// <summary>
    /// Scans a line up to the caret, tracking strings and '//' comments. Code inside a string's
    /// ${...} counts as code, so completion works there.
    /// </summary>
    private static bool IsInStringOrComment(string text, int caret)
    {
        bool inString = false;
        // One entry per open ${...}: the braces opened inside it and not yet closed.
        Stack<int> interpolations = new();
        for (int i = 0; i < caret; i++)
        {
            char c = text[i];
            if (inString)
            {
                if (c == '\\')
                    i++;
                else if (c == '"')
                    inString = false;
                else if (c == '$' && i + 1 < caret && text[i + 1] == '{')
                {
                    interpolations.Push(0);
                    inString = false;
                    i++;
                }
            }
            else if (c == '"')
                inString = true;
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '/' && i + 1 < caret)
                return true;
            else if (c == '/' && i + 1 < caret && text[i + 1] == '*')
            {
                int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0 || end + 2 > caret)
                    return true;
                i = end + 1;
            }
            else if (c == '{' && interpolations.Count > 0)
                interpolations.Push(interpolations.Pop() + 1);
            else if (c == '}' && interpolations.Count > 0)
            {
                int braces = interpolations.Pop();
                if (braces == 0)
                    inString = true;
                else
                    interpolations.Push(braces - 1);
            }
        }

        return inString;
    }

    /// <param name="dotColumn">1-based column of the '.'.</param>
    private IReadOnlyList<CompletionItem> MemberCompletions(int line, int dotColumn)
    {
        // "?." is one token, starting a column before its '.'.
        int dot = IndexWhere(t =>
            t.Line == line
            && (
                t.Column == dotColumn && t.Type == TokenType.DOT
                || t.Column == dotColumn - 1 && t.Type == TokenType.QUESTION_DOT
            )
        );
        if (dot < 0)
            return [];

        InferredType receiver = ReceiverType(dot);
        switch (receiver.Kind)
        {
            case TypeKind.List
            or TypeKind.String
            or TypeKind.Number
            or TypeKind.Set
            or TypeKind.Module
            or TypeKind.EnumValue:
                return NativeCompletions(NativeTypeOf(receiver)!);

            // An enum's members, in the order they were declared, then values and parse.
            case TypeKind.Class when receiver.Symbol!.Kind == SymbolKind.Enum:
                return receiver
                    .Symbol.Members.Select(m => new CompletionItem(
                        m.Name,
                        CompletionKind.Constant,
                        m.Signature,
                        DocFor(m.Declaration)
                    ))
                    .Concat(NativeCompletions(Library.ScriptEnumType))
                    .ToList();

            // The keys a map literal gave it, then its methods.
            case TypeKind.Map:
                return
                [
                    .. MapKeyCompletions(receiver.MapLiteral),
                    .. NativeCompletions(Library.Map),
                ];

            case TypeKind.Import:
                return ModuleMembers(receiver.Symbol!)
                    .Select(m => new CompletionItem(
                        m.Name,
                        KindOf(m),
                        m.Signature,
                        ServiceOf(m.Declaration).DocFor(m.Declaration)
                    )
                    {
                        InsertText = CallText(m),
                    })
                    .OrderBy(i => i.Label, StringComparer.OrdinalIgnoreCase)
                    .ToList();

            case TypeKind.Instance
            or TypeKind.Class:
                return MembersOf(receiver.Symbol!, receiver.Kind == TypeKind.Class)
                    .Where(m =>
                        !Interpreter.IsPrivateName(m.Name)
                        || MayUsePrivate(receiver.Symbol!, tokens[dot])
                    )
                    .Select(m => new CompletionItem(
                        m.Name,
                        m.Kind == SymbolKind.Field || m.IsGetter || m.IsSetter
                            ? CompletionKind.Field
                            : CompletionKind.Method,
                        m.Signature,
                        DocFor(m.Declaration)
                    )
                    {
                        InsertText = CallText(m),
                    })
                    .OrderBy(i => i.Label, StringComparer.OrdinalIgnoreCase)
                    .ToList();

            default:
                return [];
        }
    }

    /// <summary>How hover shows a .NET type: its constructors, or its kind and name when it has none.</summary>
    private static string TypeSignatures(HostType type) =>
        type.Constructor is { } constructor
            ? string.Join("\n", constructor.Signatures)
            : $"{(type.ClrType.IsEnum ? "enum" : "class")} {type.Name}";

    /// <summary>A native type's members by name; an enum's values come first, in order.</summary>
    private static List<CompletionItem> NativeCompletions(NativeType type)
    {
        List<string> values = [.. type.EnumOrder ?? []];
        return type
            .Methods.Select(m => new CompletionItem(
                m.Name,
                CompletionKind.Method,
                string.Join("\n", m.Signatures),
                m.Documentation
            )
            {
                InsertText = CallText(m),
            })
            .Concat(
                type.Properties.Select(p =>
                    p.HostType == null
                        ? new CompletionItem(
                            p.Name,
                            CompletionKind.Constant,
                            p.Signature,
                            p.Documentation
                        )
                        : new CompletionItem(
                            p.Name,
                            CompletionKind.Class,
                            p.Signature,
                            p.Documentation
                        )
                )
            )
            .OrderBy(i =>
                values.Contains(i.Label) && i.Kind == CompletionKind.Constant
                    ? values.IndexOf(i.Label)
                    : values.Count
            )
            .ThenBy(i => i.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// The keys of a map literal that '.' can read: those written as a name or a string that
    /// is a name, other than the names of Map methods, which '.' reads instead.
    /// </summary>
    private IEnumerable<CompletionItem> MapKeyCompletions(MapExpr? map)
    {
        if (map == null)
            return [];

        return map
            .Entries.Where(e =>
                !e.IsSpread
                && e.Key is LiteralExpr { Value: { IsStr: true } key }
                && IsName(key.GetString())
                && !Library.Map.Has(key.GetString())
            )
            .Select(e => ((LiteralExpr)e.Key).Value.GetString())
            .Distinct()
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(key => (Key: key, Hover: MapKeyHover(map, key)))
            .Select(k => new CompletionItem(
                k.Key,
                CompletionKind.Field,
                k.Hover.Title,
                k.Hover.Documentation
            ))
            .ToList();
    }

    /// <summary>True for text '.' can be followed by: a name that isn't a keyword.</summary>
    private static bool IsName(string text) =>
        text.Length > 0
        && (char.IsAsciiLetter(text[0]) || text[0] == '_')
        && text.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
        && !Scanner.Keywords.Contains(text);

    /// <summary>What hover says about 'map.key' when it reads a key.</summary>
    private HoverInfo MapKeyHover(MapExpr? map, string key)
    {
        if (LiteralEntry(map, key) is not { } entry)
            return new HoverInfo($"key {key}", $"The map's key \"{key}\", or nil if it has none.");

        string title = TypeOf(entry.Value).Description is { } type
            ? $"key {key}: {type}"
            : $"key {key}";
        string where = entry.KeyToken is { } token ? $" on line {token.Line}" : "";
        return new HoverInfo(title, $"The map's key \"{key}\", from the map literal{where}.");
    }

    /// <summary>
    /// Words that are keywords only where they are matched by their lexeme, so they aren't in
    /// <see cref="Scanner.Keywords"/>: 'enum', 'data' and 'using' are offered with the other keywords, and 'set' only
    /// where a member of a class can start.
    /// </summary>
    private static readonly string[] ContextualKeywords = ["enum", "data", "trait", "using"];

    private IReadOnlyList<CompletionItem> ScopeCompletions(
        int line,
        int column,
        int wordStartColumn
    )
    {
        List<CompletionItem> items = [];
        HashSet<string> seen = [];

        foreach (Symbol symbol in VisibleSymbols(line, column))
        {
            if (seen.Add(symbol.Name))
                items.Add(
                    new CompletionItem(
                        symbol.Name,
                        KindOf(symbol),
                        symbol.Signature,
                        DocFor(symbol.Declaration)
                    )
                    {
                        InsertText = CallText(symbol),
                    }
                );
        }

        foreach (Builtin builtin in natives)
        {
            if (seen.Add(builtin.Name))
                items.Add(
                    new CompletionItem(
                        builtin.Name,
                        CompletionKind.Builtin,
                        builtin.Signature,
                        builtin.Documentation
                    )
                    {
                        InsertText =
                            builtin is not { Module: null, Type: null } ? null
                            : builtin.Function is { } function ? CallText(function)
                            : builtin.Signature.StartsWith(
                                builtin.Name + "(",
                                StringComparison.Ordinal
                            )
                                ? CallText(builtin.Name, builtin.Signature != builtin.Name + "()")
                            : null,
                    }
                );
        }

        bool inClass = false,
            inSubclass = false;
        for (
            SymbolScope? scope = symbols.ScopeAt(line, column);
            scope != null;
            scope = scope.Parent
        )
        {
            inClass |= scope.Kind == ScopeKind.Class;
            inSubclass |= scope.Kind == ScopeKind.Base;
        }

        IEnumerable<string> keywords = Scanner.Keywords.Concat(ContextualKeywords);
        if (StartsClassMember(line, column, wordStartColumn))
            keywords = keywords.Append("set");

        foreach (string keyword in keywords)
        {
            if (keyword == "self" && !inClass || keyword == "base" && !inSubclass)
                continue;

            if (seen.Add(keyword))
                items.Add(
                    new CompletionItem(
                        keyword,
                        CompletionKind.Keyword,
                        keyword,
                        KeywordDocs.For(keyword)
                    )
                );
        }

        return items.OrderBy(i => i.Label, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// True when a word starting at a column is directly in a class body (not in a method) and
    /// at the start of a member: after '{', '}' or ';', or first on its line.
    /// </summary>
    private bool StartsClassMember(int line, int column, int wordStartColumn)
    {
        if (symbols.ScopeAt(line, column)?.Kind != ScopeKind.Class)
            return false;

        Token? before = tokens.LastOrDefault(t =>
            t.Type != TokenType.EOF
            && (t.Line < line || t.Line == line && t.Column + t.Lexeme.Length <= wordStartColumn)
        );
        return before == null
            || before.Line < line
            || before.Type is TokenType.LEFT_BRACE or TokenType.RIGHT_BRACE or TokenType.SEMICOLON;
    }

    /// <summary>
    /// Names visible at a position, innermost first. Locals count only once declared;
    /// globals are visible everywhere, since functions can refer to later globals.
    /// </summary>
    private IEnumerable<Symbol> VisibleSymbols(int line, int column)
    {
        for (
            SymbolScope? scope = symbols.ScopeAt(line, column);
            scope != null;
            scope = scope.Parent
        )
        {
            foreach (Symbol symbol in scope.Symbols)
            {
                if (scope.Kind == ScopeKind.Global || IsBefore(symbol.Declaration!, line, column))
                    yield return symbol;
            }
        }
    }

    private static bool IsBefore(Token token, int line, int column) =>
        token.Line < line || token.Line == line && token.Column + token.Lexeme.Length <= column;

    private static CompletionKind KindOf(Symbol symbol) =>
        symbol.Kind switch
        {
            SymbolKind.Parameter => CompletionKind.Parameter,
            SymbolKind.Function => CompletionKind.Function,
            SymbolKind.Class or SymbolKind.Enum => CompletionKind.Class,
            SymbolKind.EnumMember => CompletionKind.Constant,
            SymbolKind.Method => CompletionKind.Method,
            SymbolKind.Field => CompletionKind.Field,
            SymbolKind.Builtin => CompletionKind.Builtin,
            _ => CompletionKind.Variable,
        };

    // ---- Hover ----

    public HoverInfo? GetHover(int line, int column)
    {
        Token? token = TokenAt(line, column);
        if (token == null)
            return null;

        switch (token.Type)
        {
            case TokenType.NUMBER:
                return new HoverInfo($"number {token.Literal}", null);

            case TokenType.STRING when HostKeyHover(token) is { } key:
                return key;

            case TokenType.STRING:
                int length = token.Literal?.AsString()?.Length ?? 0;
                return new HoverInfo(
                    length == 1 ? "string, 1 character" : $"string, {length} characters",
                    null
                );

            case TokenType.IDENTIFIER:
                return HostKeyHover(token) ?? IdentifierHover(token);

            case TokenType.THIS when EnclosingClass(token) is { } owner:
                return new HoverInfo($"self: {owner.Name} instance", KeywordDocs.For("self"));
        }

        string? keywordDoc = KeywordDocs.For(token.Lexeme);
        return keywordDoc == null ? null : new HoverInfo(token.Lexeme, keywordDoc);
    }

    /// <summary>
    /// The variable, or variable and fields, read by the name at a position, for showing its
    /// value while the script is paused. Null for anything else: a function, class or method
    /// name, a keyword, or a field of something other than a variable ("f().x").
    /// </summary>
    public ValueReference? ValueReferenceAt(int line, int column)
    {
        Token? token = TokenAt(line, column);
        if (token is not { Type: TokenType.IDENTIFIER or TokenType.THIS })
            return null;

        // Back along "a.b.c" to the variable it starts from.
        int first = IndexOf(token);
        List<string> path = [NameOf(token)];
        while (
            first >= 2
            && IsDot(tokens[first - 1].Type)
            && tokens[first - 2].Type is TokenType.IDENTIFIER or TokenType.THIS
        )
        {
            first -= 2;
            path.Insert(0, NameOf(tokens[first]));
        }

        if (first >= 1 && IsDot(tokens[first - 1].Type))
            return null;

        Token start = tokens[first];
        bool isGlobal = false;
        if (start.Type == TokenType.IDENTIFIER)
        {
            if (
                SymbolFor(start)
                is not {
                    Kind: SymbolKind.Variable or SymbolKind.Parameter or SymbolKind.Module
                } symbol
            )
                return null;
            isGlobal = symbol.IsGlobal;
        }

        return new ValueReference(path, isGlobal, FunctionAt(start.Line, start.Column));

        static string NameOf(Token name) => name.Type == TokenType.THIS ? "self" : name.Lexeme;
    }

    /// <summary>The innermost function or lambda around a position; null at the top level.</summary>
    public SymbolScope? FunctionAt(int line, int column)
    {
        for (
            SymbolScope? scope = symbols.ScopeAt(line, column);
            scope != null;
            scope = scope.Parent
        )
        {
            if (scope.Kind == ScopeKind.Function)
                return scope;
        }

        return null;
    }

    private HoverInfo IdentifierHover(Token token)
    {
        if (symbols.IsSetKeyword(token))
            return new HoverInfo("set", KeywordDocs.For("set"));

        if (symbols.IsEnumKeyword(token))
            return new HoverInfo("enum", KeywordDocs.For("enum"));

        if (symbols.IsDataKeyword(token))
            return new HoverInfo("data", KeywordDocs.For("data"));

        if (symbols.IsTraitKeyword(token))
            return new HoverInfo(token.Lexeme, KeywordDocs.For(token.Lexeme));

        if (symbols.IsUsingKeyword(token))
            return new HoverInfo("using", KeywordDocs.For("using"));

        int index = IndexOf(token);
        if (IsMemberName(index))
            return MemberHover(token, index);

        if (Analysis.Statements.OfType<ImportStmt>().Any(i => i.DotNet == token))
        {
            return new HoverInfo(
                "import dotnet",
                "Names a .NET namespace's public types, when the host allows it: import dotnet \"System.Text\" as text; then text.StringBuilder()."
            );
        }

        Symbol? symbol = SymbolFor(token);
        if (symbol != null)
        {
            string title = symbol.Signature;
            if (
                symbol is { Kind: SymbolKind.Variable, Hint: null }
                && TypeOfSymbol(symbol).Description is { } type
            )
                title += $": {type}";
            // A lambda's parameter typed by the delegate the host expects: "parameter arena: Arena".
            else if (
                symbol is { Kind: SymbolKind.Parameter, Hint: null }
                && TypeOfSymbol(symbol) is { Kind: TypeKind.Module, Module: { } host }
            )
                title += $": {host.Name}";

            return new HoverInfo(title, Describe(symbol));
        }

        if (symbols.IsMapKey(token))
            return new HoverInfo(
                $"\"{token.Lexeme}\"",
                $"A map key: the string \"{token.Lexeme}\"."
            );

        Builtin? builtin = FindBuiltin(token.Lexeme);
        if (builtin != null)
            return new HoverInfo(
                builtin.Function is { } function
                    ? string.Join("\n", function.Signatures)
                    : builtin.Signature,
                builtin.Documentation
            );

        return new HoverInfo(token.Lexeme, "This name is not declared in this script.");
    }

    private HoverInfo MemberHover(Token member, int index)
    {
        InferredType receiver = MemberReceiverType(member, index);

        if (NativeTypeOf(receiver)?.Find(member.Lexeme) is { } method)
            return new HoverInfo(string.Join("\n", method.Signatures), method.Documentation);

        if (NativeTypeOf(receiver)?.FindProperty(member.Lexeme) is { } property)
            return property.HostType is { } type
                ? new HoverInfo(TypeSignatures(type.Value), property.Documentation)
                : new HoverInfo(property.Signature, property.Documentation);

        if (MemberOf(receiver, member.Lexeme) is { } symbol)
            return new HoverInfo(
                PropertyTitle(symbol),
                Describe(symbol)
                    + PropertyNote(symbol, MemberOf(receiver, member.Lexeme, write: true))
            );

        if (IsMapKeyAccess(receiver, member.Lexeme))
            return MapKeyHover(receiver.MapLiteral, member.Lexeme);

        return new HoverInfo(
            $"property {member.Lexeme}",
            "A field or method; which one is only known when the script runs."
        );
    }

    /// <summary>A getter's signature with the type it gives, when that is known.</summary>
    private string PropertyTitle(Symbol symbol) =>
        symbol.IsGetter && symbol.Hint == null && TypeOfSymbol(symbol).Description is { } type
            ? $"{symbol.Signature}: {type}"
            : symbol.Signature;

    /// <summary>Says whether a property can be assigned: a getter with a setter, a getter alone, or a setter alone.</summary>
    private static string PropertyNote(Symbol read, Symbol? write) =>
        read switch
        {
            { IsGetter: true } when write is { IsSetter: true } =>
                "\n\nHas a setter, so it can be assigned.",
            { IsGetter: true } => "\n\nRead-only: it has no setter.",
            { IsSetter: true } => "\n\nWrite-only: it has no getter.",
            _ => "",
        };

    private string Describe(Symbol symbol)
    {
        LanguageService owner = ServiceOf(symbol.Declaration);
        if (owner != this)
            return owner.Describe(symbol) + $" In {Path.GetFileName(symbol.Declaration!.File)}.";

        int line = symbol.Declaration?.Line ?? 0;
        string where = symbol.Kind switch
        {
            SymbolKind.Field => $"First assigned on line {line}.",
            SymbolKind.Method or SymbolKind.EnumMember => $"Declared on line {line}.",
            _ when symbol.IsGlobal => $"Declared on line {line} (global).",
            _ => $"Declared on line {line}.",
        };

        string? doc = DocFor(symbol.Declaration);
        return doc == null ? where : doc + "\n\n" + where;
    }

    /// <summary>
    /// The '//' comment lines directly above a declaration's line, without their slashes.
    /// A blank line or code in between means they aren't its documentation.
    /// </summary>
    private string? DocFor(Token? declaration)
    {
        if (declaration == null)
            return null;

        if (ServiceOf(declaration) is var owner && owner != this)
            return owner.DocFor(declaration);

        return Comment.DocAbove(declaration.Line, ownLineComments);
    }

    // ---- Definition ----

    /// <summary>Where the name at a position is declared; null for built-ins and non-names.</summary>
    public SourceLocation? GetDefinition(int line, int column)
    {
        Token? declaration = SymbolAtPosition(line, column)?.Declaration
            ?? MapKeyAtPosition(line, column);
        // The members every error class has from Error are declared in no file there is to open.
        return declaration == null || declaration.File == ErrorClass.File
            ? null
            : LocationOf(declaration);
    }

    /// <summary>For 'map.key' at a position, where the map literal the map came from writes the key.</summary>
    private Token? MapKeyAtPosition(int line, int column)
    {
        Token? token = TokenAt(line, column);
        if (
            token?.Type != TokenType.IDENTIFIER
            || IndexOf(token) is var index && !IsMemberName(index)
        )
            return null;

        InferredType receiver = MemberReceiverType(token, index);
        return IsMapKeyAccess(receiver, token.Lexeme)
            ? LiteralEntry(receiver.MapLiteral, token.Lexeme)?.KeyToken
            : null;
    }

    /// <summary>The symbol named by the identifier at a position: a variable, function, class or member.</summary>
    private Symbol? SymbolAtPosition(int line, int column)
    {
        Token? token = TokenAt(line, column);
        if (token?.Type != TokenType.IDENTIFIER)
            return null;

        // 'c.area = v' runs the setter, so that is where it leads.
        int index = IndexOf(token);
        return IsMemberName(index)
            ? MemberOf(
                MemberReceiverType(token, index),
                token.Lexeme,
                write: symbols.MemberAccessAt(token)?.IsWrite == true
            )
            : SymbolFor(token);
    }

    /// <summary>The symbol a name token refers to, looked up by name if it wasn't resolved (e.g. mid-edit).</summary>
    private Symbol? SymbolFor(Token name) =>
        ServiceOf(name) is var owner && owner != this
            ? owner.SymbolFor(name)
            : symbols.SymbolAt(name)
                ?? VisibleSymbols(name.Line, name.Column)
                    .FirstOrDefault(s => s.Name == name.Lexeme);
}
