using Smolt.Ast;
using Smolt.Parser;
using Smolt.Runtime;

namespace Smolt.Tooling;

internal enum TypeKind
{
    Unknown,
    Number,
    Bool,
    List,
    String,
    Set,
    Map,

    /// <summary>A module such as Math, or one loaded from a .NET assembly, in <see cref="InferredType.Module"/>.</summary>
    Module,

    /// <summary>An instance of the class in <see cref="InferredType.Symbol"/>.</summary>
    Instance,

    /// <summary>The class in <see cref="InferredType.Symbol"/> itself.</summary>
    Class,

    /// <summary>The function or method in <see cref="InferredType.Symbol"/>.</summary>
    Function,

    /// <summary>The lambda in <see cref="InferredType.Lambda"/>.</summary>
    Lambda,

    /// <summary>A function known only by its hint, "function(Order): string", in <see cref="InferredType.Hinted"/>.</summary>
    HintedFunction,

    /// <summary>An imported file, named by the import's symbol in <see cref="InferredType.Symbol"/>.</summary>
    Import,

    /// <summary>A member of the enum in <see cref="InferredType.Symbol"/>; the enum itself is a <see cref="Class"/>.</summary>
    EnumValue,
}

/// <summary>What a value statically appears to be. Only a best guess: Smolt is dynamically typed.</summary>
/// <remarks>
/// For a list made by a literal, <see cref="Literal"/> is that literal, so an item's type can be guessed from its items;
/// for a map made by one, <see cref="MapLiteral"/> is, so its keys and their values' types are known.
/// For one typed by a hint with types in '&lt;&gt;', as "list&lt;Order&gt;", <see cref="Hinted"/> is that hint.
/// </remarks>
internal readonly record struct InferredType(
    TypeKind Kind,
    Symbol? Symbol = null,
    LambdaExpression? Lambda = null,
    ListExpr? Literal = null,
    NativeType? Module = null,
    MapExpr? MapLiteral = null,
    TypeHint? Hinted = null
)
{
    public static readonly InferredType Unknown = new(TypeKind.Unknown);

    /// <summary>How hover describes the type, or null if there's nothing useful to say.</summary>
    public string? Description =>
        Kind switch
        {
            TypeKind.Instance => $"{Symbol!.Name} instance",
            TypeKind.EnumValue => Symbol!.Name,
            TypeKind.Number => "number",
            TypeKind.Bool => "boolean",
            TypeKind.List => "list",
            TypeKind.String => "string",
            TypeKind.Set => "set",
            TypeKind.Map => "map",
            TypeKind.HintedFunction => Hinted!.Text,
            _ => null,
        };
}

/// <summary>
/// Lightweight type inference: follows variable initializers, constructor calls, 'self',
/// field assignments and function returns far enough to know which class a value is an
/// instance of. Anything else, such as a parameter, is unknown.
/// </summary>
public sealed partial class LanguageService
{
    // Symbols whose type is being worked out, to stop on cycles like "let a = b; let b = a;".
    private readonly HashSet<Symbol> inferring = [];

    private InferredType TypeOf(Expr? expr) =>
        expr switch
        {
            ListExpr list => new InferredType(TypeKind.List, Literal: list),
            MapExpr map => new InferredType(TypeKind.Map, MapLiteral: map),
            LiteralExpr { Value.IsStr: true } => new InferredType(TypeKind.String),
            LiteralExpr { Value.IsNumber: true } => new InferredType(TypeKind.Number),
            LiteralExpr { Value.IsBool: true } => new InferredType(TypeKind.Bool),
            BinaryExpr { Operator.Type: TokenType.PLUS } plus => TypeOfSum(
                TypeOf(plus.Left),
                TypeOf(plus.Right)
            ),
            BinaryExpr { Operator.Type: TokenType.MINUS } minus when IsDate(TypeOf(minus.Left)) =>
                IsDate(TypeOf(minus.Right))
                    ? new InferredType(TypeKind.Number)
                    : TypeOf(minus.Left),
            BinaryExpr
            {
                Operator.Type: TokenType.MINUS
                    or TokenType.STAR
                    or TokenType.SLASH
                    or TokenType.PERCENT
                    or TokenType.STAR_STAR
                    or TokenType.AMPERSAND
                    or TokenType.BAR
                    or TokenType.TILDE
                    or TokenType.LESS_LESS
                    or TokenType.GREATER_GREATER
            } => new InferredType(TypeKind.Number),
            BinaryExpr
            {
                Operator.Type: TokenType.GREATER
                    or TokenType.GREATER_EQUAL
                    or TokenType.LESS
                    or TokenType.LESS_EQUAL
                    or TokenType.EQUAL_EQUAL
                    or TokenType.BANG_EQUAL
                    or TokenType.IN
                    or TokenType.IS
            } => new InferredType(TypeKind.Bool),
            UnaryExpr { Operator.Type: TokenType.MINUS or TokenType.TILDE } => new InferredType(
                TypeKind.Number
            ),
            UnaryExpr { Operator.Type: TokenType.BANG } => new InferredType(TypeKind.Bool),
            IndexExpr index => TypeOf(index.Object) switch
            {
                { Literal: { } literal } => FirstKnown(literal.Items),
                { Kind: TypeKind.List, Hinted: { } } list => ItemTypeOf(list),
                { Kind: TypeKind.Map, Hinted: { } } map => ValueTypeOf(map),
                { Kind: TypeKind.String } => new InferredType(TypeKind.String),
                { MapLiteral: { } map }
                    when index.Index is LiteralExpr { Value: { IsStr: true } key } => LiteralEntry(
                    map,
                    key.GetString()
                )
                    is { } entry
                    ? TypeOf(entry.Value)
                    : InferredType.Unknown,
                _ => InferredType.Unknown,
            },
            IndexSetExpr indexSet => TypeOf(indexSet.Value),
            SuperSetExpr superSet => TypeOf(superSet.Value),
            GroupingExpr grouping => TypeOf(grouping.Expression),
            OptionalChainExpr chain => TypeOf(chain.Expression),
            AssignmentExpr assignment => TypeOf(assignment.Value),
            CompoundAssignExpr compound => compound.Operator.Type switch
            {
                TokenType.PLUS => TypeOfSum(TypeOf(compound.Target), TypeOf(compound.Value)),
                TokenType.QUESTION_QUESTION => TypeOf(compound.Target)
                    is { Kind: not TypeKind.Unknown } target
                    ? target
                    : TypeOf(compound.Value),
                _ => new InferredType(TypeKind.Number),
            },
            ConditionalExpr conditional => Agreed(
                TypeOf(conditional.ThenValue),
                TypeOf(conditional.ElseValue)
            ),
            MatchExpr { Arms.Count: > 0 } match => match
                .Arms.Select(a => TypeOf(a.Value))
                .Aggregate(Agreed),
            LogicalExpr { Operator.Type: TokenType.QUESTION_QUESTION } coalesce => TypeOf(
                coalesce.Left
            )
                is { Kind: not TypeKind.Unknown } left
                ? left
                : TypeOf(coalesce.Right),
            LambdaExpression lambda => new InferredType(TypeKind.Lambda, Lambda: lambda),
            VariableExpr variable => TypeOfName(variable.Name),
            ThisExpr self => EnclosingClass(self.Keyword) is { } owner
                ? new InferredType(
                    InStaticMethod(self.Keyword) ? TypeKind.Class : TypeKind.Instance,
                    owner
                )
                : InferredType.Unknown,
            SuperExpr super => SuperclassAt(super.Keyword) is { } baseClass
            && FindMember(baseClass, super.Method.Lexeme, InStaticMethod(super.Keyword))
                is { } method
                ? TypeOfSymbol(method)
                : InferredType.Unknown,
            CallExpr call => CallResult(call),
            GetExpr get => TypeOfMember(TypeOf(get.Object), get.Name.Lexeme),
            _ => InferredType.Unknown,
        };

    /// <summary>The type two branches share, or unknown when they differ.</summary>
    private static InferredType Agreed(InferredType a, InferredType b) =>
        a.Kind == b.Kind ? a : InferredType.Unknown;

    private InferredType TypeOfName(Token name)
    {
        Symbol? symbol = SymbolFor(name);
        if (symbol != null)
            return TypeOfSymbol(symbol);

        // A module, or an object the host set as a global.
        Builtin? builtin = FindBuiltin(name.Lexeme);
        return (builtin?.Module ?? builtin?.ObjectType) is { } module
            ? new InferredType(TypeKind.Module, Module: module)
            : InferredType.Unknown;
    }

    private static InferredType TypeOfSum(InferredType left, InferredType right) =>
        (left.Kind, right.Kind) switch
        {
            (TypeKind.List, _) => new InferredType(TypeKind.List),
            (TypeKind.Set, TypeKind.Set) => new InferredType(TypeKind.Set),
            (TypeKind.String, _) or (_, TypeKind.String) => new InferredType(TypeKind.String),
            (TypeKind.Number, TypeKind.Number) => new InferredType(TypeKind.Number),
            _ when IsDate(left) => left,
            _ => InferredType.Unknown,
        };

    /// <summary>Whether a type is a Date, which + and - a number keep.</summary>
    private static bool IsDate(InferredType type) =>
        type.Kind == TypeKind.Module && type.Module?.ClrType == typeof(StandardLibrary.Date);

    /// <summary>The standard library methods a value has: string, list, set and map methods, or a module's.</summary>
    internal static NativeType? NativeTypeOf(InferredType type) =>
        type.Kind switch
        {
            TypeKind.EnumValue => Library.ScriptEnumValue,
            TypeKind.Class when type.Symbol is { Kind: SymbolKind.Enum } => Library.ScriptEnumType,
            TypeKind.String => Library.String,
            TypeKind.Number => Library.Number,
            TypeKind.List => Library.List,
            TypeKind.Set => Library.Set,
            TypeKind.Map => Library.Map,
            TypeKind.Module => type.Module,
            _ => null,
        };

    /// <summary>The standard library method a callee names, such as list.map or input.</summary>
    private NativeMethod? NativeCallee(Expr callee, out InferredType receiver)
    {
        receiver = InferredType.Unknown;
        if (callee is GetExpr get)
        {
            receiver = TypeOf(get.Object);
            return NativeMember(NativeTypeOf(receiver), get.Name.Lexeme);
        }

        return callee is VariableExpr variable && SymbolFor(variable.Name) == null
            ? FindBuiltin(variable.Name.Lexeme)?.Function
            : null;
    }

    /// <summary>
    /// What 'type.name(...)' calls: a method, or for a type in a .NET namespace (text.StringBuilder),
    /// the type's constructor.
    /// </summary>
    private static NativeMethod? NativeMember(NativeType? type, string name) =>
        type?.Find(name) ?? type?.FindProperty(name)?.HostType?.Value.Constructor;

    private InferredType TypeOfMember(InferredType receiver, string name)
    {
        if (NativeTypeOf(receiver)?.FindProperty(name) is { } property)
        {
            return (property.Members ?? property.ReturnsObject?.Value) is { } module
                ? new InferredType(TypeKind.Module, Module: module)
                : TypeOfResult(property.Returns, receiver);
        }

        if (IsMapKeyAccess(receiver, name))
            return LiteralEntry(receiver.MapLiteral, name) is { } entry
                ? TypeOf(entry.Value)
                : InferredType.Unknown;

        return MemberOf(receiver, name) is { } member ? TypeOfSymbol(member) : InferredType.Unknown;
    }

    /// <summary>True when 'receiver.name' reads a map's key: the receiver is a map and no Map method has the name.</summary>
    private static bool IsMapKeyAccess(InferredType receiver, string name) =>
        receiver.Kind == TypeKind.Map && !Library.Map.Has(name);

    /// <summary>
    /// The entry a map literal gives a key written as a name or a string, or null. The last one
    /// wins, as when the literal runs.
    /// </summary>
    private static MapEntry? LiteralEntry(MapExpr? map, string key) =>
        map?.Entries.LastOrDefault(e =>
            !e.IsSpread
            && e.Key is LiteralExpr { Value: { IsStr: true } value }
            && value.GetString() == key
        );

    private InferredType CallResult(CallExpr call)
    {
        if (NativeCallee(call.Callee, out InferredType receiver) is not { } native)
            return ResultOf(TypeOf(call.Callee));

        // Status.parse(name) gives one of the enum's members, if any.
        if (
            receiver is { Kind: TypeKind.Class, Symbol.Kind: SymbolKind.Enum }
            && native.Name == "parse"
        )
            return new InferredType(TypeKind.EnumValue, receiver.Symbol);

        // An object a .NET module returns, such as an Http response, completes like a module.
        return native.ReturnsObject is { } members
            ? new InferredType(TypeKind.Module, Module: members.Value)
            : TypeOfResult(native.Returns, receiver);
    }

    private static InferredType TypeOfResult(ResultKind kind, InferredType receiver) =>
        kind switch
        {
            ResultKind.String => new InferredType(TypeKind.String),
            ResultKind.Number => new InferredType(TypeKind.Number),
            ResultKind.Bool => new InferredType(TypeKind.Bool),
            ResultKind.List => new InferredType(TypeKind.List),
            ResultKind.Set => new InferredType(TypeKind.Set),
            ResultKind.Map => new InferredType(TypeKind.Map),
            ResultKind.Same => receiver,
            _ => InferredType.Unknown,
        };

    private InferredType TypeOfSymbol(Symbol symbol)
    {
        // A symbol from an imported file is typed by that file's service, which can see its names.
        if (ServiceOf(symbol.Declaration) is var owner && owner != this)
            return owner.TypeOfSymbol(symbol);

        if (
            symbol.Kind is SymbolKind.Parameter or SymbolKind.Variable or SymbolKind.Field
            && TypeOfHint(symbol.Hint) is { Kind: not TypeKind.Unknown } hinted
        )
            return hinted;

        switch (symbol.Kind)
        {
            // A written hint wins, even "any" or one naming nothing.
            case SymbolKind.Parameter when symbol.Hint != null:
                return InferredType.Unknown;
            case SymbolKind.Parameter when inferring.Add(symbol):
                try
                {
                    return CallbackParameterType(symbol);
                }
                finally
                {
                    inferring.Remove(symbol);
                }
            case SymbolKind.Module when symbol.DotNetNamespace != null:
                return ImportedNamespace(symbol) is { } names
                    ? new InferredType(TypeKind.Module, Module: names)
                    : InferredType.Unknown;
            case SymbolKind.Module:
                return ImportedAssembly(symbol) is { } assembly
                    ? new InferredType(TypeKind.Module, Module: assembly)
                    : new InferredType(TypeKind.Import, symbol);
            case SymbolKind.Class or SymbolKind.Enum:
                return new InferredType(TypeKind.Class, symbol);
            case SymbolKind.EnumMember:
                return new InferredType(TypeKind.EnumValue, symbol.Owner);
            // A guess, for completion: a thrown value could be anything, but most catches see an Error.
            case SymbolKind.Variable when symbol.IsCaughtError:
                return new InferredType(
                    TypeKind.Module,
                    Module: NativeModules.TypeOfObject(typeof(StandardLibrary.ErrorValue))
                );
            case SymbolKind.Method when symbol.IsGetter:
                return ResultOf(new InferredType(TypeKind.Function, symbol));
            case SymbolKind.Method when symbol.IsSetter:
                return InferredType.Unknown;
            case SymbolKind.Variable when symbol.LoopOver != null && inferring.Add(symbol):
                try
                {
                    return TypeOfLoopVariable(symbol);
                }
                finally
                {
                    inferring.Remove(symbol);
                }
            case SymbolKind.Function or SymbolKind.Method:
                return new InferredType(TypeKind.Function, symbol);
            case SymbolKind.Variable or SymbolKind.Field when inferring.Add(symbol):
                try
                {
                    return symbol.Kind == SymbolKind.Variable
                        ? TypeOf(symbol.Initializer)
                        : FirstKnown(symbol.Assignments);
                }
                finally
                {
                    inferring.Remove(symbol);
                }
            default:
                return InferredType.Unknown;
        }
    }

    /// <summary>What calling a value returns.</summary>
    /// <summary>What calling a generator function gives: a generator, whose members complete.</summary>
    private static InferredType GeneratorType =>
        new(TypeKind.Module, Module: NativeModules.TypeOfObject(typeof(StandardLibrary.Generator)));

    private static bool IsGenerator(InferredType callee) =>
        callee.Kind == TypeKind.Function && callee.Symbol?.Function is { IsGenerator: true };

    private InferredType ResultOf(InferredType callee)
    {
        if (callee.Kind == TypeKind.Class)
            return callee.Symbol?.Kind == SymbolKind.Enum
                ? InferredType.Unknown
                : new InferredType(TypeKind.Instance, callee.Symbol);

        if (
            callee.Kind == TypeKind.Function
            && ServiceOf(callee.Symbol!.Declaration) is var owner
            && owner != this
        )
            return owner.ResultOf(callee);

        if (IsGenerator(callee))
            return GeneratorType;

        // "(id): string => ...": the hint, read by the service of the file that declares it.
        if (callee is { Kind: TypeKind.Lambda, Lambda: { ReturnHint: { } returns } lambda })
            return ServiceOf(lambda.Keyword) is var declaring && declaring != this
                ? declaring.TypeOfHint(returns)
                : TypeOfHint(returns);

        if (
            callee.Kind == TypeKind.Function
            && TypeOfHint(callee.Symbol!.Hint) is { Kind: not TypeKind.Unknown } hinted
        )
            return hinted;

        if (callee is { Kind: TypeKind.HintedFunction, Hinted: { } function })
            return TypeInHint(function.Result);

        if (callee.Kind != TypeKind.Function || !inferring.Add(callee.Symbol!))
            return InferredType.Unknown;

        try
        {
            return FirstKnown(callee.Symbol!.Returns);
        }
        finally
        {
            inferring.Remove(callee.Symbol!);
        }
    }

    /// <summary>The type a hint names: a kind of value, an instance of a class, or a host object. "any" and a "function" without its types say nothing more.</summary>
    private InferredType TypeOfHint(TypeHint? hint)
    {
        if (hint == null)
            return InferredType.Unknown;

        // A union is one type only when, nil aside, it names one.
        if (hint.IsUnion)
            return hint.Options.Where(o => !o.IsNil).ToList() is [var only]
                ? TypeOfHint(only)
                : InferredType.Unknown;

        if (hint.IsBuiltin)
        {
            TypeHint? hinted = hint.Arguments.Count > 0 ? hint : null;
            return hint.Base switch
            {
                "number" => new InferredType(TypeKind.Number),
                "string" => new InferredType(TypeKind.String),
                "boolean" => new InferredType(TypeKind.Bool),
                "list" => new InferredType(TypeKind.List, Hinted: hinted),
                "set" => new InferredType(TypeKind.Set, Hinted: hinted),
                "map" => new InferredType(TypeKind.Map, Hinted: hinted),
                "generator" => GeneratorType with { Hinted = hinted },
                "function" when hint.Inputs != null => new InferredType(
                    TypeKind.HintedFunction,
                    Hinted: hint
                ),
                _ => InferredType.Unknown,
            };
        }

        if (HostTypeOfHint(hint) is { } host)
            return new InferredType(TypeKind.Module, Module: host);

        return TypeOf(hint.Type) is { Kind: TypeKind.Class } type
            ? new InferredType(
                type.Symbol?.Kind == SymbolKind.Enum ? TypeKind.EnumValue : TypeKind.Instance,
                type.Symbol
            )
            : InferredType.Unknown;
    }

    /// <summary>What a list's, set's, generator's or string's items are; unknown when it can't tell.</summary>
    private InferredType ItemTypeOf(InferredType collection) =>
        collection switch
        {
            { Kind: TypeKind.String } => new InferredType(TypeKind.String),
            { Literal: { } literal } => FirstKnown(literal.Items),
            { Kind: not TypeKind.Map, Hinted: { } hint } => TypeOfHintArgument(hint, 0),
            _ => InferredType.Unknown,
        };

    /// <summary>A map's keys' type: from "map&lt;string, number&gt;", or a literal's keys, which are names or strings.</summary>
    private InferredType KeyTypeOf(InferredType map) =>
        map switch
        {
            { Hinted: { } hint } => TypeOfHintArgument(hint, 0),
            { MapLiteral: { } literal }
                when literal.Entries.Count > 0
                    && literal.Entries.All(e =>
                        e.Name != null || e.KeyToken?.Type == TokenType.STRING
                    ) => new InferredType(TypeKind.String),
            _ => InferredType.Unknown,
        };

    /// <summary>A map's values' type: from "map&lt;string, number&gt;", or a literal's values.</summary>
    private InferredType ValueTypeOf(InferredType map) =>
        map switch
        {
            { Hinted: { } hint } => TypeOfHintArgument(hint, 1),
            { MapLiteral: { } literal } => FirstKnown(
                literal.Entries.Where(e => !e.IsSpread && !e.IsElement).Select(e => e.Value)
            ),
            _ => InferredType.Unknown,
        };

    /// <summary>One of a hint's types in '&lt;&gt;', typed by the service of the file the hint is written in.</summary>
    private InferredType TypeOfHintArgument(TypeHint hint, int index)
    {
        return TypeInHint(hint.Arguments.ElementAtOrDefault(index));
    }

    /// <summary>The type a hint inside another names, by the service of the file it is written in.</summary>
    private InferredType TypeInHint(TypeHint? hint) =>
        hint == null ? InferredType.Unknown : OwnerOf(hint).TypeOfHint(hint);

    private LanguageService OwnerOf(TypeHint hint) =>
        FirstTokenOf(hint.Type) is { } token ? ServiceOf(token) : this;

    private static Token? FirstTokenOf(Expr expr) =>
        expr switch
        {
            VariableExpr variable => variable.Name,
            GetExpr get => FirstTokenOf(get.Object),
            _ => null,
        };

    /// <summary>A for loop's variable: an item, a map's key or value, or a position, of what it loops over.</summary>
    private InferredType TypeOfLoopVariable(Symbol symbol)
    {
        InferredType over = TypeOf(symbol.LoopOver!);
        bool map = over.Kind == TypeKind.Map;
        return symbol.LoopPart switch
        {
            LoopPart.Item => map ? KeyTypeOf(over) : ItemTypeOf(over),
            LoopPart.Value => map ? ValueTypeOf(over) : ItemTypeOf(over),
            _ => map ? KeyTypeOf(over)
            : over.Kind == TypeKind.Unknown ? InferredType.Unknown
            : new InferredType(TypeKind.Number),
        };
    }

    private InferredType FirstKnown(IEnumerable<Expr> values)
    {
        foreach (Expr value in values)
        {
            InferredType type = TypeOf(value);
            if (type.Kind != TypeKind.Unknown)
                return type;
        }

        return InferredType.Unknown;
    }

    /// <summary>The class whose method contains a token, which is what 'self' means there.</summary>
    private Symbol? EnclosingClass(Token token)
    {
        for (
            SymbolScope? scope = symbols.ScopeAt(token.Line, token.Column);
            scope != null;
            scope = scope.Parent
        )
        {
            if (scope.Kind == ScopeKind.Class)
                return scope.Owner;
        }

        return null;
    }

    /// <summary>
    /// True when code at the token may use the '_' members of the class: it is written inside
    /// that class or one it inherits from, as the interpreter checks.
    /// </summary>
    private bool MayUsePrivate(Symbol classSymbol, Token at) =>
        EnclosingClass(at) is { } inside && ClassChain(classSymbol).Contains(inside);

    /// <summary>True inside a static method, where 'self' and 'base' mean classes rather than instances.</summary>
    private bool InStaticMethod(Token token)
    {
        for (
            SymbolScope? scope = symbols.ScopeAt(token.Line, token.Column);
            scope != null;
            scope = scope.Parent
        )
        {
            if (scope.Parent?.Kind == ScopeKind.Class)
                return scope.Owner is { IsStatic: true };
        }

        return false;
    }

    /// <summary>The superclass of the class around a token, which is what 'base' means there.</summary>
    private Symbol? SuperclassAt(Token token) =>
        EnclosingClass(token) is { } owner ? SuperclassOf(owner) : null;

    private Symbol? SuperclassOf(Symbol classSymbol) =>
        classSymbol.Superclass is not { } name ? null
        : SymbolFor(name) is { } found
            ? found.Kind == SymbolKind.Class ? found
                : null
        : name.Lexeme == "Error" && FindBuiltin("Error") != null ? ErrorSymbol
        : null;

    /// <summary>A class followed by its superclasses, stopping if the chain loops.</summary>
    private IEnumerable<Symbol> ClassChain(Symbol classSymbol)
    {
        HashSet<Symbol> seen = [];
        for (
            Symbol? current = classSymbol;
            current != null && seen.Add(current);
            current = SuperclassOf(current)
        )
            yield return current;
    }

    /// <summary>
    /// A member of a class or its superclasses. Fields come first, as at runtime,
    /// where an instance's fields hide methods of the same name. On an instance only
    /// fields and instance methods count; on the class itself, only static methods.
    /// A property's getter comes before its setter, unless write asks for the setter
    /// ('c.area = v'), which is what runs there.
    /// </summary>
    private Symbol? FindMember(
        Symbol classSymbol,
        string name,
        bool onClass = false,
        bool write = false
    )
    {
        IEnumerable<Symbol> named = MemberCandidates(classSymbol, onClass)
            .Where(m => m.Name == name);
        Symbol? found = named.FirstOrDefault();
        return write && found is { IsGetter: true }
            ? named.FirstOrDefault(m => m.IsSetter) ?? found
            : found;
    }

    private Symbol? MemberOf(InferredType receiver, string name, bool write = false) =>
        receiver.Kind switch
        {
            TypeKind.Import => ModuleMembers(receiver.Symbol!).FirstOrDefault(m => m.Name == name),
            TypeKind.Instance or TypeKind.Class when receiver.Symbol != null => FindMember(
                receiver.Symbol,
                name,
                receiver.Kind == TypeKind.Class,
                write
            ),
            _ => null,
        };

    /// <summary>The getter and setter of one property, as one member: references and rename cover both.</summary>
    private static bool SameProperty(Symbol a, Symbol b) =>
        a == b
        || (a.IsGetter || a.IsSetter)
            && (b.IsGetter || b.IsSetter)
            && a.Owner == b.Owner
            && a.Name == b.Name
            && a.IsStatic == b.IsStatic;

    /// <summary>The members reachable on an instance, or on the class when onClass is set (other than 'init').</summary>
    private IEnumerable<Symbol> MembersOf(Symbol classSymbol, bool onClass = false)
    {
        HashSet<string> seen = [];
        foreach (Symbol member in MemberCandidates(classSymbol, onClass))
        {
            if (member.Name != "init" && seen.Add(member.Name))
                yield return member;
        }
    }

    /// <summary>The traits a class takes, as their symbols; those that can't be found are left out.</summary>
    private IEnumerable<Symbol> TraitsOf(Symbol classSymbol)
    {
        if (classSymbol.Traits.Count == 0)
            yield break;

        LanguageService service = ServiceOf(classSymbol.Declaration);
        foreach (Expr trait in classSymbol.Traits)
        {
            if (service.TypeOf(trait) is { Kind: TypeKind.Class, Symbol: { IsTrait: true } found })
                yield return found;
        }
    }

    /// <summary>Whether a class, a class it inherits from, or (for a trait) the trait itself, is or takes another class or trait.</summary>
    private bool IsOrTakes(Symbol classSymbol, Symbol other) =>
        ClassChain(classSymbol).Any(c => c == other || TraitsOf(c).Contains(other));

    private IEnumerable<Symbol> MemberCandidates(Symbol classSymbol, bool onClass)
    {
        List<Symbol> chain = ClassChain(classSymbol).ToList();

        // A getter is found before a setter of the same name, wherever each is declared. A
        // class's own members come before the defaults of the traits it takes, as at run time,
        // and a trait's required methods (which have no body) after every member that has one.
        List<Symbol> methods = chain
            .SelectMany(c => c.Members.Concat(TraitsOf(c).SelectMany(t => t.Members)))
            .Where(m => m.IsStatic == onClass)
            .OrderBy(m => m.IsRequired)
            .ThenBy(m => m.IsSetter)
            .ToList();
        if (onClass)
            return methods;

        // Assigning a property runs its setter rather than making a field, so a "field" of a
        // property's name (assigned through 'self' in a subclass) isn't one.
        HashSet<string> properties = methods
            .Where(m => m.IsGetter || m.IsSetter)
            .Select(m => m.Name)
            .ToHashSet();
        return chain
            .SelectMany(c => c.Fields)
            .Where(f => !properties.Contains(f.Name))
            .Concat(methods);
    }

    // ---- Receivers ----

    /// <summary>
    /// The type of the value left of the '.' before a member name. Uses the parsed
    /// access when there is one, otherwise re-parses the text before the '.'.
    /// </summary>
    private InferredType MemberReceiverType(Token member, int index)
    {
        MemberAccess? access = symbols.MemberAccessAt(member);
        if (access == null)
            return ReceiverType(index - 1);

        InferredType type = TypeOf(access.Object);
        return access.ViaBase && type.Kind == TypeKind.Class && !InStaticMethod(member)
            ? type with
            {
                Kind = TypeKind.Instance,
            }
            : type;
    }

    /// <summary>The type of the value left of the '.' token at an index.</summary>
    private InferredType ReceiverType(int dot)
    {
        if (dot < 1)
            return InferredType.Unknown;

        Token before = tokens[dot - 1];
        if (before.Type == TokenType.SUPER)
            return SuperclassAt(before) is { } superclass
                ? new InferredType(
                    InStaticMethod(before) ? TypeKind.Class : TypeKind.Instance,
                    superclass
                )
                : InferredType.Unknown;

        return TypeOf(ParseChain(dot - 1));
    }

    /// <summary>
    /// Parses the call-and-property chain ending at a token, such as "c.grow(1)" or "self.shape".
    /// The code around it may not parse while it is being typed, so this works from the tokens.
    /// The tokens are the analysis's own, so names that were resolved keep their symbols.
    /// </summary>
    private Expr? ParseChain(int end)
    {
        int start = ChainStart(end);
        if (start < 0)
            return null;

        Token last = tokens[end];
        List<Token> chain = [.. tokens.Skip(start).Take(end - start + 1)];
        chain.Add(
            new Token(TokenType.SEMICOLON, ";", null, last.Line, last.Column + last.Lexeme.Length)
        );
        chain.Add(new Token(TokenType.EOF, "", null, last.Line, last.Column + last.Lexeme.Length));

        SmoltLang.DiagnosticCollector errors = new();
        List<Stmt> statements = new Parser.Parser(chain, errors).Parse();

        return
            !errors.Diagnostics.Any(d => !d.IsWarning)
            && statements is [ExpressionStmt { Expr: var expr }]
            ? expr
            : null;
    }

    /// <returns>The index of the chain's first token, or -1 if the token can't end one.</returns>
    private int ChainStart(int end)
    {
        int i = end;
        while (true)
        {
            Token token = tokens[i];
            switch (token.Type)
            {
                case TokenType.RIGHT_PAREN:
                {
                    int open = MatchingOpen(i);
                    if (open < 0)
                        return -1;

                    // "f(...)" is a call, so the chain continues with its callee; otherwise a grouping starts it.
                    if (
                        open > 0
                        && tokens[open - 1].Type
                            is TokenType.IDENTIFIER
                                or TokenType.RIGHT_PAREN
                                or TokenType.RIGHT_SQUARE
                                or TokenType.THIS
                    )
                    {
                        i = open - 1;
                        continue;
                    }

                    return open;
                }

                case TokenType.RIGHT_SQUARE:
                {
                    int open = MatchingOpen(i);
                    if (open < 0)
                        return -1;

                    // "list[...]" is an index, so the chain continues with the list; otherwise a list literal starts it.
                    if (
                        open > 0
                        && tokens[open - 1].Type
                            is TokenType.IDENTIFIER
                                or TokenType.RIGHT_PAREN
                                or TokenType.RIGHT_SQUARE
                                or TokenType.THIS
                    )
                    {
                        i = open - 1;
                        continue;
                    }

                    // "list?.[...]": the same, past the "?.".
                    if (open > 1 && tokens[open - 1].Type == TokenType.QUESTION_DOT)
                    {
                        i = open - 2;
                        continue;
                    }

                    return open;
                }

                case TokenType.IDENTIFIER:
                    if (i >= 2 && IsDot(tokens[i - 1].Type))
                    {
                        if (tokens[i - 2].Type == TokenType.SUPER)
                            return i - 2;

                        i -= 2;
                        continue;
                    }

                    return i;

                case TokenType.THIS
                or TokenType.STRING
                or TokenType.NUMBER:
                    return i;

                default:
                    return -1;
            }
        }
    }

    /// <summary>The opening bracket matching the closing one at an index, or -1.</summary>
    private int MatchingOpen(int close)
    {
        int depth = 0;
        for (int i = close; i >= 0; i--)
        {
            switch (tokens[i].Type)
            {
                case TokenType.RIGHT_PAREN or TokenType.RIGHT_SQUARE or TokenType.RIGHT_BRACE:
                    depth++;
                    break;
                case TokenType.LEFT_PAREN or TokenType.LEFT_SQUARE or TokenType.LEFT_BRACE:
                    if (--depth == 0)
                        return i;
                    break;
            }
        }

        return -1;
    }
}
