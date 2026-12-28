using Smolt.Ast;
using Smolt.Parser;

namespace Smolt.Tooling;

public enum SymbolKind
{
    Variable,
    Parameter,
    Function,
    Class,
    Method,
    Builtin,

    /// <summary>An instance field, declared by its first 'self.name = ...' assignment.</summary>
    Field,

    /// <summary>The name an import gives another file's globals.</summary>
    Module,

    /// <summary>An enum declared in the script, whose members are its <see cref="Symbol.Members"/>.</summary>
    Enum,

    /// <summary>A member of an enum, such as Shipped in Status.Shipped; its owner is the enum.</summary>
    EnumMember,
}

/// <summary>A declared name: a variable, parameter, function, class or method.</summary>
public sealed class Symbol
{
    public required string Name { get; init; }
    public required SymbolKind Kind { get; init; }

    /// <summary>The declaring token; null for built-ins.</summary>
    public Token? Declaration { get; init; }

    /// <summary>A one-line description, e.g. "fun fib(n)" or "class B &lt; A".</summary>
    public required string Signature { get; init; }

    public bool IsGlobal { get; init; }

    /// <summary>For variables: the initial value, used to infer what the variable holds.</summary>
    public Expr? Initializer { get; init; }

    /// <summary>For functions and methods: the parameter names.</summary>
    public IReadOnlyList<string> Parameters { get; init; } = [];

    /// <summary>For functions and methods: the values of their return statements.</summary>
    public List<Expr> Returns { get; } = [];

    /// <summary>For fields: every value assigned through 'self'.</summary>
    public List<Expr> Assignments { get; } = [];

    /// <summary>For imports: the file name as written in the import.</summary>
    public string? ImportPath { get; init; }

    /// <summary>For 'import dotnet' names: the .NET namespace as written.</summary>
    public string? DotNetNamespace { get; init; }

    /// <summary>For methods: declared 'static', so reached through the class.</summary>
    public bool IsStatic { get; init; }

    /// <summary>For a catch block's variable: what was caught, most often an Error.</summary>
    public bool IsCaughtError { get; internal set; }

    /// <summary>For methods: a getter, read as a property rather than called.</summary>
    public bool IsGetter { get; init; }

    /// <summary>For methods: a setter, 'set name(value)', run when the property is assigned.</summary>
    public bool IsSetter { get; init; }

    /// <summary>For methods and fields: the class that declares them.</summary>
    public Symbol? Owner { get; init; }

    /// <summary>For subclasses: the superclass name as written.</summary>
    public Token? Superclass { get; init; }

    /// <summary>For a trait's symbol (a <see cref="SymbolKind.Class"/>): it is a trait, not a class.</summary>
    public bool IsTrait { get; init; }

    /// <summary>For a class: the traits after 'with', as written (a name, or 'shapes.Named').</summary>
    public IReadOnlyList<Expr> Traits { get; init; } = [];

    /// <summary>For a trait's method: it has no body, so a class taking the trait must have it.</summary>
    public bool IsRequired { get; init; }

    /// <summary>A variable's or parameter's type hint, or for a function or method, the hint for what it returns.</summary>
    public TypeHint? Hint { get; init; }

    /// <summary>For a for loop's variable: the collection it loops over.</summary>
    public Expr? LoopOver { get; internal set; }

    /// <summary>For a for loop's variable: which part of each pass it holds.</summary>
    public LoopPart LoopPart { get; internal set; }

    /// <summary>For functions and methods: the declaration, with its parameters and their hints.</summary>
    public IFunctionNode? Function { get; init; }

    /// <summary>For classes: their methods. For enums: their members, in order.</summary>
    public List<Symbol> Members { get; } = [];

    /// <summary>For classes: fields assigned through 'self' in their methods.</summary>
    public List<Symbol> Fields { get; } = [];
}

/// <summary>
/// What a for loop's variable holds of each pass: "for (let x in xs)" the item (a map's key);
/// "for (let i, x in xs)" the position (a map's key), then the item (a map's value).
/// </summary>
public enum LoopPart
{
    Item,
    Position,
    Value,
}

/// <summary>A property access, 'object.name' or 'base.name', as written in the source.</summary>
/// <param name="Object">The receiver; for 'base.name', the class's superclass expression.</param>
/// <param name="ViaBase">True for 'base.name'.</param>
/// <param name="IsWrite">True for 'object.name = value'.</param>
/// <param name="IsUpdate">True for 'object.name += value' and 'object.name++', which read and then write.</param>
public sealed record MemberAccess(
    Token Name,
    Expr Object,
    bool ViaBase,
    bool IsWrite = false,
    bool IsUpdate = false
);

public enum ScopeKind
{
    Global,
    Block,
    Function,

    /// <summary>The scope holding 'self' around a class's methods.</summary>
    Class,

    /// <summary>The scope holding 'base' around a subclass's methods.</summary>
    Base,
}

/// <summary>A scope in the source, with the names declared directly in it.</summary>
public sealed class SymbolScope(ScopeKind kind, SourceSpan? span, SymbolScope? parent)
{
    public ScopeKind Kind { get; } = kind;

    /// <summary>The text the scope covers; null for the global scope (the whole file).</summary>
    public SourceSpan? Span { get; } = span;

    public SymbolScope? Parent { get; } = parent;

    /// <summary>For class scopes: the class whose methods the scope holds. For a method's own scope: the method.</summary>
    public Symbol? Owner { get; init; }
    public List<Symbol> Symbols { get; } = [];
    public List<SymbolScope> Children { get; } = [];

    public bool Contains(int line, int column) => Span?.Contains(line, column) ?? true;
}

/// <summary>
/// Every declaration in a script, the scopes they live in, and which declaration
/// each identifier token refers to. Filled in by the <see cref="Runtime.Resolver"/>.
/// </summary>
public sealed class SymbolTable
{
    private readonly Dictionary<Token, Symbol> references = new(ReferenceEqualityComparer.Instance);
    private readonly List<Token> unresolvedGlobals = [];

    private readonly List<MemberAccess> memberAccesses = [];
    private readonly Dictionary<Token, MemberAccess> memberAccessByName = new(
        ReferenceEqualityComparer.Instance
    );

    public SymbolScope Global { get; } = new(ScopeKind.Global, null, null);

    /// <summary>The symbol a token names, whether it is the declaration or a use.</summary>
    public Symbol? SymbolAt(Token token) => references.GetValueOrDefault(token);

    /// <summary>Every token that names a symbol (not counting member accesses), in source order.</summary>
    public IEnumerable<Token> ReferencesTo(Symbol symbol) =>
        references
            .Where(r => r.Value == symbol)
            .Select(r => r.Key)
            .OrderBy(t => t.Line)
            .ThenBy(t => t.Column);

    /// <summary>Every 'a.b' in the parsed source.</summary>
    public IReadOnlyList<MemberAccess> MemberAccesses => memberAccesses;

    public MemberAccess? MemberAccessAt(Token name) => memberAccessByName.GetValueOrDefault(name);

    internal void AddReference(Token token, Symbol symbol) => references[token] = symbol;

    private readonly HashSet<Token> mapKeys = new(ReferenceEqualityComparer.Instance);

    /// <summary>True for a bare name used as a map key, as in { name: "Ada" }, which names no variable.</summary>
    public bool IsMapKey(Token token) => mapKeys.Contains(token);

    internal void AddMapKey(Token token) => mapKeys.Add(token);

    private readonly HashSet<Token> shorthands = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// True for a name that is both a map's key and a variable: "{ name }" as a literal, or as a
    /// pattern. Renaming the variable must keep the key, so it becomes "{ name: newName }".
    /// </summary>
    public bool IsShorthand(Token token) => shorthands.Contains(token);

    internal void AddShorthand(Token token) => shorthands.Add(token);

    private readonly HashSet<Token> setKeywords = new(ReferenceEqualityComparer.Instance);

    /// <summary>True for the 'set' starting a setter, which the scanner sees as a plain name.</summary>
    public bool IsSetKeyword(Token token) => setKeywords.Contains(token);

    internal void AddSetKeyword(Token token) => setKeywords.Add(token);

    private readonly HashSet<Token> dataKeywords = new(ReferenceEqualityComparer.Instance);

    /// <summary>True for the 'data' starting a data class, which the scanner sees as a plain name.</summary>
    public bool IsDataKeyword(Token token) => dataKeywords.Contains(token);

    private readonly HashSet<Token> traitKeywords = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether a name token is the word 'trait' starting a trait, or 'with' in a class header.</summary>
    public bool IsTraitKeyword(Token token) => traitKeywords.Contains(token);

    internal void AddTraitKeyword(Token token) => traitKeywords.Add(token);

    internal void AddDataKeyword(Token token) => dataKeywords.Add(token);

    private readonly HashSet<Token> enumKeywords = new(ReferenceEqualityComparer.Instance);

    /// <summary>True for the 'enum' starting an enum, which the scanner sees as a plain name.</summary>
    public bool IsEnumKeyword(Token token) => enumKeywords.Contains(token);

    internal void AddEnumKeyword(Token token) => enumKeywords.Add(token);

    private readonly HashSet<Token> usingKeywords = new(ReferenceEqualityComparer.Instance);

    /// <summary>True for the 'using' starting a using statement, which the scanner sees as a plain name.</summary>
    public bool IsUsingKeyword(Token token) => usingKeywords.Contains(token);

    internal void AddUsingKeyword(Token token) => usingKeywords.Add(token);

    private readonly List<MatchExpr> matchExpressions = [];

    /// <summary>Every match expression, in the order the Resolver met them.</summary>
    public IReadOnlyList<MatchExpr> MatchExpressions => matchExpressions;

    internal void AddMatch(MatchExpr match) => matchExpressions.Add(match);

    private readonly List<(Token Jump, Stmt After)> unreachable = [];

    /// <summary>The first statement after each return, throw, break or continue in the same block, which never runs.</summary>
    public IReadOnlyList<(Token Jump, Stmt After)> Unreachable => unreachable;

    internal void AddUnreachable(Token jump, Stmt after) => unreachable.Add((jump, after));

    private readonly List<MapExpr> mapLiterals = [];
    private readonly List<IndexSetExpr> indexWrites = [];

    /// <summary>Every map literal, in source order.</summary>
    public IReadOnlyList<MapExpr> MapLiterals => mapLiterals;

    /// <summary>Every 'x[key] = value', in source order.</summary>
    public IReadOnlyList<IndexSetExpr> IndexWrites => indexWrites;

    internal void AddMapLiteral(MapExpr map) => mapLiterals.Add(map);

    internal void AddIndexWrite(IndexSetExpr write) => indexWrites.Add(write);

    private readonly HashSet<Token> builtinHints = new(ReferenceEqualityComparer.Instance);
    private readonly List<TypeHint> typeHints = [];

    /// <summary>True for a hint's name such as 'number', which names no variable.</summary>
    public bool IsBuiltinHint(Token token) => builtinHints.Contains(token);

    /// <summary>Every type hint that names a class, in source order.</summary>
    public IReadOnlyList<TypeHint> ClassHints => typeHints;

    private readonly List<CallExpr> calls = [];
    private readonly List<(Symbol Function, ReturnStmt Return)> hintedReturns = [];

    /// <summary>Every call, in the order the Resolver met them.</summary>
    public IReadOnlyList<CallExpr> Calls => calls;

    /// <summary>Every 'return value;' in a function or method with a hint for what it returns.</summary>
    public IReadOnlyList<(Symbol Function, ReturnStmt Return)> HintedReturns => hintedReturns;

    internal void AddCall(CallExpr call) => calls.Add(call);

    internal void AddHintedReturn(Symbol function, ReturnStmt returnStatement) =>
        hintedReturns.Add((function, returnStatement));

    /// <summary>The name in `x is number` or the pattern `number n`, which names a built-in type, not a variable.</summary>
    internal void AddBuiltinType(Expr type)
    {
        if (type is VariableExpr name)
            builtinHints.Add(name.Name);
    }

    private readonly HashSet<Token> argumentNames = new(ReferenceEqualityComparer.Instance);

    /// <summary>True for the name of a named argument, `timeout` in `f(timeout: 5)`, which names a parameter, not a variable.</summary>
    public bool IsArgumentName(Token token) => argumentNames.Contains(token);

    internal void AddArgumentName(Token name) => argumentNames.Add(name);

    private readonly HashSet<Token> labels = new(ReferenceEqualityComparer.Instance);

    /// <summary>True for a loop's label, in `outer: for` or `break outer`, which names no variable.</summary>
    public bool IsLabel(Token token) => labels.Contains(token);

    internal void AddLabel(Token label) => labels.Add(label);

    internal void AddHint(TypeHint hint)
    {
        if (hint is { IsBuiltin: true, Type: VariableExpr name })
            builtinHints.Add(name.Name);
        else
            typeHints.Add(hint);
    }

    internal void AddMemberAccess(MemberAccess access)
    {
        memberAccesses.Add(access);
        memberAccessByName[access.Name] = access;
    }

    /// <summary>Marks the access a name token made as also writing, for compound assignment and '++'/'--'.</summary>
    internal void MarkUpdate(Token name)
    {
        if (!memberAccessByName.TryGetValue(name, out MemberAccess? access))
            return;

        MemberAccess updated = access with { IsUpdate = true };
        memberAccesses[memberAccesses.LastIndexOf(access)] = updated;
        memberAccessByName[name] = updated;
    }

    /// <summary>The scope a symbol is declared in, or null for class members.</summary>
    public SymbolScope? ScopeOf(Symbol symbol)
    {
        Stack<SymbolScope> pending = new([Global]);
        while (pending.Count > 0)
        {
            SymbolScope scope = pending.Pop();
            if (scope.Symbols.Contains(symbol))
                return scope;
            foreach (SymbolScope child in scope.Children)
                pending.Push(child);
        }

        return null;
    }

    /// <summary>Records a use of a name that wasn't found in any local scope.</summary>
    internal void AddGlobalReference(Token token) => unresolvedGlobals.Add(token);

    /// <summary>Links uses of globals to their declarations, which may come later in the file.</summary>
    internal void LinkGlobals()
    {
        Dictionary<string, Symbol> globals = new();
        foreach (Symbol symbol in Global.Symbols)
            globals.TryAdd(symbol.Name, symbol);

        foreach (Token token in unresolvedGlobals)
        {
            if (globals.TryGetValue(token.Lexeme, out Symbol? symbol))
                references[token] = symbol;
        }

        unresolvedGlobals.Clear();
    }

    /// <summary>The innermost scope containing a position.</summary>
    public SymbolScope ScopeAt(int line, int column)
    {
        SymbolScope scope = Global;
        while (true)
        {
            SymbolScope? child = scope.Children.LastOrDefault(c => c.Contains(line, column));
            if (child == null)
                return scope;
            scope = child;
        }
    }
}
