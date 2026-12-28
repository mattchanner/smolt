using Smolt.Ast;
using Smolt.Parser;
using Smolt.Runtime;

namespace Smolt.Tooling;

/// <summary>
/// Checks values against type hints where both are known: a call's arguments against the
/// parameters' hints, what a function returns against its return hint, and a hinted 'let'
/// against its initial value. The problems are warnings, shown as you type; at run time a
/// parameter's hint is checked as the function is entered (<see cref="HintChecks"/>).
/// </summary>
/// <remarks>
/// A warning must never be wrong, so the types here come from <see cref="KnownTypeOf"/>, which,
/// unlike the best guess <see cref="TypeOf"/> gives completion, is unknown unless the value is
/// certain to be of that type (or nil, which fits every hint): a literal, a constructor call, a
/// hinted parameter, variable or function, a variable never assigned again, a function whose
/// every return agrees.
/// </remarks>
public sealed partial class LanguageService
{
    /// <summary>What a hint accepts: a built-in type by name, instances of a class and its subclasses, or a host type.</summary>
    private readonly record struct Expected(
        string Text,
        string? Builtin = null,
        Symbol? Class = null,
        NativeType? Host = null,
        IReadOnlyList<Expected>? Options = null,
        TypeHint? Function = null
    );

    private HashSet<Symbol>? reassigned;
    private Dictionary<string, NativeType>? hostTypes;

    private IEnumerable<Diagnostic> HintDiagnostics()
    {
        foreach (CallExpr call in symbols.Calls)
        {
            foreach (Diagnostic problem in CallHintDiagnostics(call))
                yield return problem;
        }

        foreach ((Symbol function, ReturnStmt returned) in symbols.HintedReturns)
        {
            if (
                ExpectedOf(function.Hint) is not { } expected
                || KnownTypeOf(returned.Value) is var type && Fits(type, expected) != false
            )
                continue;

            int at = IndexOf(returned.Keyword) + 1;
            if (at > 0 && at < tokens.Count)
                yield return Warning(
                    at,
                    ExpressionEnd(at),
                    $"'{function.Name}' is hinted to return {expected.Text}, but this is {Describe(type, expected)}."
                );
        }

        foreach (
            Symbol variable in AllSymbols(symbols.Global)
                .SelectMany(s => s.Kind == SymbolKind.Class ? [s, .. s.Fields] : new[] { s })
                .Where(s =>
                    s
                        is {
                            Kind: SymbolKind.Variable or SymbolKind.Field,
                            Hint: not null,
                            Initializer: not null,
                        }
                )
        )
        {
            if (
                ExpectedOf(variable.Hint) is not { } expected
                || KnownTypeOf(variable.Initializer) is var type && Fits(type, expected) != false
            )
                continue;

            int at = IndexOf(variable.Declaration!);
            if (at >= 0)
                yield return Warning(
                    at,
                    at,
                    $"'{variable.Name}' is hinted {expected.Text}, but is given {Describe(type, expected)}."
                );
        }
    }

    private IEnumerable<Diagnostic> CallHintDiagnostics(CallExpr call)
    {
        if (call.HasSpread)
            yield break;

        if (KnownTypeOf(call.Callee) is { Kind: TypeKind.HintedFunction, Hinted: { } hinted })
        {
            foreach (Diagnostic problem in HintedCallDiagnostics(call, hinted))
                yield return problem;
            yield break;
        }

        if (CalleeOf(call.Callee) is not { } callee)
            yield break;

        (IFunctionNode function, LanguageService owner, string name) = callee;
        List<(int Start, int End)>? written = null;
        int fixedCount = function.HasRest
            ? function.Parameters.Count - 1
            : function.Parameters.Count;
        int positional = 0;
        for (int i = 0; i < call.Arguments.Count; i++)
        {
            // A named argument goes to the parameter of its name, the others in order.
            Token? argumentName = call.Names?[i];
            int slot =
                argumentName != null
                    ? function.Parameters.FindIndex(p => p.Lexeme == argumentName.Lexeme)
                    : positional++;
            if (argumentName != null && slot < 0)
            {
                int at = IndexOf(argumentName);
                if (at >= 0)
                    yield return Warning(
                        at,
                        at,
                        $"{name} has no parameter named '{argumentName.Lexeme}'."
                    );
                continue;
            }

            if (
                slot >= fixedCount
                || owner.ExpectedOf(function.ParameterHints.ElementAtOrDefault(slot))
                    is not { } expected
            )
                continue;

            InferredType type = KnownTypeOf(call.Arguments[i]);
            if (Fits(type, expected) != false)
                continue;

            written ??= ArgumentTokens(call);
            if (written.Count == call.Arguments.Count)
                yield return Warning(
                    written[i].Start,
                    written[i].End,
                    $"{name}({function.Parameters[slot].Lexeme}: {expected.Text}) is given {Describe(type, expected)}."
                );
        }
    }

    /// <summary>A call of a parameter or variable hinted "function(Order): string": its arguments against those types.</summary>
    private IEnumerable<Diagnostic> HintedCallDiagnostics(CallExpr call, TypeHint hint)
    {
        if (call.Names != null)
            yield break;

        List<(int Start, int End)> written = ArgumentTokens(call);
        if (written.Count != call.Arguments.Count)
            yield break;

        string name = call.Callee switch
        {
            VariableExpr variable => variable.Name.Lexeme,
            GetExpr get => get.Name.Lexeme,
            _ => "The function",
        };
        for (int i = 0; i < Math.Min(call.Arguments.Count, hint.Inputs!.Count); i++)
        {
            TypeHint input = hint.Inputs[i];
            InferredType type = KnownTypeOf(call.Arguments[i]);
            if (OwnerOf(input).ExpectedOf(input) is { } expected && Fits(type, expected) == false)
                yield return Warning(
                    written[i].Start,
                    written[i].End,
                    $"{name} is hinted {hint.Text}, but is given {Describe(type, expected)}."
                );
        }
    }

    /// <summary>The function a call runs, the service of the file it is declared in, and its name for messages.</summary>
    private (IFunctionNode Function, LanguageService Owner, string Name)? CalleeOf(Expr callee)
    {
        InferredType type = callee is SuperExpr ? TypeOf(callee) : KnownTypeOf(callee);
        switch (type)
        {
            case {
                Kind: TypeKind.Function,
                Symbol: { IsGetter: false, IsSetter: false, Function: { } function } symbol
            }:
                return (function, ServiceOf(symbol.Declaration), symbol.Name);
            case { Kind: TypeKind.Class, Symbol: { } classSymbol }:
                LanguageService owner = ServiceOf(classSymbol.Declaration);
                return
                    owner.FindMember(classSymbol, "init")
                        is { Kind: SymbolKind.Method, Function: { } init } initializer
                    ? (init, owner.ServiceOf(initializer.Declaration), classSymbol.Name)
                    : null;
            case { Kind: TypeKind.Lambda, Lambda: { } lambda }:
                return (
                    lambda,
                    ServiceOf(lambda.Keyword),
                    callee is VariableExpr variable ? variable.Name.Lexeme : "lambda"
                );
            default:
                return null;
        }
    }

    /// <summary>
    /// The token ranges of a call's arguments, including one piped in with '|&gt;' (as the '|&gt;'
    /// itself); fewer than the call has when they can't be found.
    /// </summary>
    private List<(int Start, int End)> ArgumentTokens(CallExpr call)
    {
        int paren = IndexOf(call.Paren);
        if (paren < 0)
            return [];

        if (call.Paren.Type == TokenType.PIPE)
            return [(paren, paren)];

        // The call's token is its ')'.
        if (call.Paren.Type == TokenType.RIGHT_PAREN && (paren = MatchingOpen(paren)) < 0)
            return [];

        List<(int Start, int End)> arguments = ArgumentsOf(paren);
        if (
            arguments.Count == call.Arguments.Count - 1
            && paren >= 1
            && ChainStart(paren - 1) is var start and > 0
            && tokens[start - 1].Type == TokenType.PIPE
        )
            arguments.Insert(0, (start - 1, start - 1));

        return arguments;
    }

    /// <summary>The last token of the expression starting at an index, on its line: up to ';', ',', or a closing bracket that it didn't open.</summary>
    private int ExpressionEnd(int start)
    {
        int depth = 0,
            end = start;
        for (int i = start; i < tokens.Count && tokens[i].Line == tokens[start].Line; i++)
        {
            switch (tokens[i].Type)
            {
                case TokenType.LEFT_PAREN or TokenType.LEFT_SQUARE or TokenType.LEFT_BRACE:
                    depth++;
                    break;
                case TokenType.RIGHT_PAREN
                or TokenType.RIGHT_SQUARE
                or TokenType.RIGHT_BRACE when --depth < 0:
                    return end;
                case TokenType.SEMICOLON or TokenType.COMMA or TokenType.EOF when depth == 0:
                    return end;
            }

            end = i;
        }

        return end;
    }

    /// <summary>A warning covering the tokens from one index to another, or only the first when they span lines.</summary>
    private Diagnostic Warning(int start, int end, string message)
    {
        Token first = tokens[start],
            last = tokens[end];
        int length =
            last.Line == first.Line
                ? last.Column + last.Lexeme.Length - first.Column
                : first.Lexeme.Length;
        return new Diagnostic(DiagnosticKind.Semantic, first.Line, first.Column, length, message)
        {
            IsWarning = true,
        };
    }

    private static IEnumerable<Symbol> AllSymbols(SymbolScope scope) =>
        scope.Symbols.Concat(scope.Children.SelectMany(AllSymbols));

    // ---- Hints ----

    /// <summary>What a hint accepts, or null when it accepts anything or names nothing this service knows.</summary>
    private Expected? ExpectedOf(TypeHint? hint)
    {
        if (hint == null || hint.Text == "any")
            return null;

        // A union expects any of its parts, so one part that accepts anything (or names nothing known) makes it accept anything.
        if (hint.IsUnion)
        {
            List<Expected> options = [];
            foreach (TypeHint option in hint.Options.Where(o => !o.IsNil))
            {
                if (ExpectedOf(option) is not { } expected)
                    return null;
                options.Add(expected);
            }

            return new Expected(hint.Text, Options: options);
        }

        if (hint.IsBuiltin)
            return new Expected(
                hint.Text,
                Builtin: hint.Base,
                Function: hint.Inputs == null ? null : hint
            );

        if (HostTypeOfHint(hint) is { } host)
            return new Expected(hint.Text, Host: host);

        return TypeOf(hint.Type) is { Kind: TypeKind.Class, Symbol: { } classSymbol }
            ? new Expected(hint.Text, Class: classSymbol)
            : null;
    }

    /// <summary>Whether a value of a type fits a hint; null when the type isn't known.</summary>
    private bool? Fits(InferredType type, Expected expected)
    {
        if (type.Kind == TypeKind.Unknown)
            return null;

        if (expected.Options is { } options)
        {
            bool? fits = false;
            foreach (Expected option in options)
            {
                bool? one = Fits(type, option);
                if (one == true)
                    return true;
                if (one == null)
                    fits = null;
            }

            return fits;
        }

        if (expected.Function is { } function && FunctionMismatch(type, function) != null)
            return false;

        if (expected.Builtin is { } builtin)
        {
            return builtin switch
            {
                "number" => type.Kind == TypeKind.Number,
                "string" => type.Kind == TypeKind.String,
                "boolean" => type.Kind == TypeKind.Bool,
                "list" => type.Kind == TypeKind.List,
                "set" => type.Kind == TypeKind.Set,
                "map" => type.Kind == TypeKind.Map,
                "function" => type.Kind
                    is TypeKind.Function
                        or TypeKind.Lambda
                        or TypeKind.Class
                        or TypeKind.HintedFunction,
                "generator" => type.Kind == TypeKind.Module
                    && type.Module?.ClrType == typeof(StandardLibrary.Generator),
                _ => null,
            };
        }

        if (expected.Class is { Kind: SymbolKind.Enum } enumSymbol)
            return type is { Kind: TypeKind.EnumValue } && type.Symbol == enumSymbol;

        if (expected.Class is { } classSymbol)
        {
            return type is { Kind: TypeKind.Instance, Symbol: { } instanceClass }
                ? ServiceOf(instanceClass.Declaration).IsOrTakes(instanceClass, classSymbol)
                : false;
        }

        // A class of the script's own that inherits from Error.
        if (
            type is { Kind: TypeKind.Instance, Symbol: { } errorClass }
            && expected.Host!.ClrType == typeof(StandardLibrary.ErrorValue)
        )
            return ServiceOf(errorClass.Declaration).IsOrTakes(errorClass, ErrorSymbol);

        // A host type is matched by its .NET type, a derived type fitting; by name when either has none.
        if (type is not { Kind: TypeKind.Module, Module: { } module })
            return false;

        return module.ClrType != null && expected.Host!.ClrType != null
            ? expected.Host.ClrType.IsAssignableFrom(module.ClrType)
            : module.Name == expected.Host!.Name || module.Bases.Contains(expected.Host.Name);
    }

    /// <summary>
    /// Why a function can't be one a hint such as "function(Order): string" describes: it can't be
    /// called with that many arguments, or certainly gives something else. Null when it may be.
    /// </summary>
    private string? FunctionMismatch(InferredType type, TypeHint hint)
    {
        IFunctionNode? function = type switch
        {
            { Kind: TypeKind.Lambda } => type.Lambda,
            { Kind: TypeKind.Function } => type.Symbol!.Function,
            _ => null,
        };
        if (function == null)
            return null;

        int given = hint.Inputs!.Count,
            most = function.Parameters.Count,
            least = Runtime.Parameters.FixedCount(most, function.Defaults, function.HasRest);
        if (given < least || given > most && !function.HasRest)
            return most == 0
                ? "a function that takes no arguments"
                : $"a function that takes {(least == most ? "" : given < least ? "at least " : "at most ")}{(given < least ? least : most)} argument{((given < least ? least : most) == 1 ? "" : "s")}";

        if (hint.Result == null || OwnerOf(hint.Result).ExpectedOf(hint.Result) is not { } expected)
            return null;

        InferredType result = type.Lambda is { } lambda
            ? KnownLambdaResult(lambda)
            : KnownResultOf(type);
        return Fits(result, expected) == false
            ? $"a function that returns {Describe(result, expected)}"
            : null;
    }

    /// <summary>What an arrow certainly gives: its return hint, or the type of the one value it returns.</summary>
    private InferredType KnownLambdaResult(LambdaExpression lambda) =>
        ServiceOf(lambda.Keyword) is var owner && owner != this ? owner.KnownLambdaResult(lambda)
        : lambda.ReturnHint is { } hint ? TypeOfHint(hint)
        : lambda.Body is [.. var before, ReturnStmt { Value: { } value }]
        && before.All(s => s is LetPatternStmt)
            ? KnownTypeOf(value)
        : InferredType.Unknown;

    /// <summary>The value for a message about what a hint expected, saying how a function differs.</summary>
    private string Describe(InferredType type, Expected expected) =>
        (expected.Function is { } function ? FunctionMismatch(type, function) : null)
        ?? Describe(type);

    private static string Describe(InferredType type) =>
        type.Kind switch
        {
            TypeKind.Instance => HintChecks.WithArticle(type.Symbol!.Name),
            TypeKind.Class => $"the class {type.Symbol!.Name}",
            TypeKind.Function or TypeKind.Lambda or TypeKind.HintedFunction => "a function",
            TypeKind.Module => HintChecks.WithArticle(type.Module!.Name),
            TypeKind.Import => "a module",
            _ => HintChecks.WithArticle(type.Description ?? "value"),
        };

    // ---- Host types ----

    /// <summary>
    /// The host type a hint names, such as HttpResponse, when the hint is a plain name the script
    /// doesn't declare and one of the host's objects has a type of that name; otherwise null.
    /// </summary>
    /// <remarks>
    /// A hint such as text.StringBuilder, naming a type in a .NET namespace the script imported,
    /// names that type's instances; one naming an enum, that enum's values.
    /// </remarks>
    private NativeType? HostTypeOfHint(TypeHint hint) =>
        hint.Type switch
        {
            VariableExpr { Name: var name } when SymbolFor(name) == null => HostTypes()
                .GetValueOrDefault(name.Lexeme),
            GetExpr when NamespaceTypeOfHint(hint) is { } type => ValuesOf(type),
            _ => null,
        };

    /// <summary>The type in a .NET namespace a hint such as text.StringBuilder names, enums included; otherwise null.</summary>
    private HostType? NamespaceTypeOfHint(TypeHint hint) =>
        hint.Type is GetExpr get
            ? NativeTypeOf(TypeOf(get.Object))?.FindProperty(get.Name.Lexeme)?.HostType?.Value
            : null;

    /// <summary>
    /// The types of the .NET objects the built-ins give scripts, by name: objects a host set as
    /// globals, and those that functions and module functions return.
    /// </summary>
    /// <remarks>
    /// A type the host added with AddType is here under the name scripts use, as its instances'
    /// <see cref="NativeType"/>; an enum as its values' (<see cref="Library.EnumValues(System.Type, string)"/>).
    /// </remarks>
    private Dictionary<string, NativeType> HostTypes()
    {
        if (hostTypes != null)
            return hostTypes;

        Dictionary<string, NativeType> found = [];
        foreach (Builtin builtin in natives)
        {
            if (builtin.ObjectType is { } type)
                found.TryAdd(type.Name, type);
            if (builtin.Function?.ReturnsObject is { } result)
                found.TryAdd(result.Value.Name, result.Value);
            foreach (NativeMethod method in builtin.Module?.Methods ?? [])
            {
                if (method.ReturnsObject is { } returned)
                    found.TryAdd(returned.Value.Name, returned.Value);
            }
        }

        // Names the script's built-ins already use, such as a module's, aren't types.
        foreach (Builtin builtin in natives)
            found.Remove(builtin.Name);

        foreach (Builtin builtin in natives)
        {
            if (builtin.Instances is { } added)
                found[builtin.Name] = added;
        }

        return hostTypes = found;
    }

    /// <summary>What a value of a host type has: an object's members, or for an enum its values' name, value and has.</summary>
    private static NativeType ValuesOf(HostType type) => Builtin.ValuesOf(type);

    // ---- Known types ----

    /// <summary>
    /// The type a value certainly has, if it isn't nil; unknown when it might have another.
    /// Hints are taken at their word.
    /// </summary>
    private InferredType KnownTypeOf(Expr? expr) =>
        expr switch
        {
            LiteralExpr or ListExpr or MapExpr or LambdaExpression => TypeOf(expr),
            GroupingExpr grouping => KnownTypeOf(grouping.Expression),
            BinaryExpr
            {
                Operator.Type: TokenType.GREATER
                    or TokenType.GREATER_EQUAL
                    or TokenType.LESS
                    or TokenType.LESS_EQUAL
                    or TokenType.EQUAL_EQUAL
                    or TokenType.BANG_EQUAL
                    or TokenType.IN
            } => new InferredType(TypeKind.Bool),
            BinaryExpr
            {
                Operator.Type: TokenType.STAR
                    or TokenType.SLASH
                    or TokenType.PERCENT
                    or TokenType.STAR_STAR
                    or TokenType.AMPERSAND
                    or TokenType.BAR
                    or TokenType.TILDE
                    or TokenType.LESS_LESS
                    or TokenType.GREATER_GREATER
            } => new InferredType(TypeKind.Number),
            BinaryExpr { Operator.Type: TokenType.PLUS } plus => KnownSum(
                KnownTypeOf(plus.Left),
                KnownTypeOf(plus.Right)
            ),
            BinaryExpr { Operator.Type: TokenType.MINUS } minus => (
                KnownTypeOf(minus.Left).Kind,
                KnownTypeOf(minus.Right).Kind
            ) switch
            {
                (TypeKind.Number, TypeKind.Number) => new InferredType(TypeKind.Number),
                (TypeKind.Set, TypeKind.Set) => new InferredType(TypeKind.Set),
                _ => InferredType.Unknown,
            },
            UnaryExpr { Operator.Type: TokenType.BANG } => new InferredType(TypeKind.Bool),
            UnaryExpr { Operator.Type: TokenType.MINUS or TokenType.TILDE } => new InferredType(
                TypeKind.Number
            ),
            ConditionalExpr conditional => KnownTypeOf(conditional.ThenValue) is var then
            && Same(then, KnownTypeOf(conditional.ElseValue))
                ? then
                : InferredType.Unknown,
            VariableExpr variable => SymbolFor(variable.Name) is { } symbol
                ? KnownTypeOfSymbol(symbol)
                : TypeOfName(variable.Name),
            GetExpr { Optional: false } get => KnownMember(
                KnownTypeOf(get.Object),
                get.Name.Lexeme
            ),
            CallExpr call => KnownResult(call),
            _ => InferredType.Unknown,
        };

    /// <summary>The same type: the same kind, and the same class or host type.</summary>
    private static bool Same(InferredType a, InferredType b) =>
        a.Kind == b.Kind && a.Symbol == b.Symbol && a.Module == b.Module && a.Lambda == b.Lambda;

    private static InferredType KnownSum(InferredType left, InferredType right) =>
        (left.Kind, right.Kind) switch
        {
            (TypeKind.List, _) => new InferredType(TypeKind.List),
            (TypeKind.String, _) => new InferredType(TypeKind.String),
            (TypeKind.Number, TypeKind.Number) => new InferredType(TypeKind.Number),
            (TypeKind.Set, TypeKind.Set) => new InferredType(TypeKind.Set),
            // "x" on the right makes a string of anything but a list.
            (not TypeKind.Unknown, TypeKind.String) => new InferredType(TypeKind.String),
            _ => InferredType.Unknown,
        };

    private InferredType KnownTypeOfSymbol(Symbol symbol)
    {
        if (ServiceOf(symbol.Declaration) is var owner && owner != this)
            return owner.KnownTypeOfSymbol(symbol);

        switch (symbol.Kind)
        {
            case SymbolKind.Class or SymbolKind.Enum:
                return new InferredType(TypeKind.Class, symbol);
            case SymbolKind.EnumMember:
                return new InferredType(TypeKind.EnumValue, symbol.Owner);
            case SymbolKind.Module:
                return TypeOfSymbol(symbol);
            case SymbolKind.Method:
                return symbol.IsGetter ? KnownResultOf(new InferredType(TypeKind.Function, symbol))
                    : symbol.IsSetter ? InferredType.Unknown
                    : new InferredType(TypeKind.Function, symbol);
        }

        if (IsReassigned(symbol))
            return InferredType.Unknown;

        if (symbol.Kind == SymbolKind.Function)
            return new InferredType(TypeKind.Function, symbol);

        if (symbol.Kind is not (SymbolKind.Variable or SymbolKind.Parameter))
            return InferredType.Unknown;

        if (TypeOfHint(symbol.Hint) is { Kind: not TypeKind.Unknown } hinted)
            return hinted;

        if (symbol.Initializer == null || !inferring.Add(symbol))
            return InferredType.Unknown;

        try
        {
            return KnownTypeOf(symbol.Initializer);
        }
        finally
        {
            inferring.Remove(symbol);
        }
    }

    /// <summary>A member read through '.': a module's global, a class's static method, an instance's method, a host value's property.</summary>
    private InferredType KnownMember(InferredType receiver, string name)
    {
        switch (receiver.Kind)
        {
            case TypeKind.Import:
            case TypeKind.Class or TypeKind.Instance when receiver.Symbol != null:
                // A field may hold anything, and hides a method of the same name.
                return MemberOf(receiver, name) is { Kind: not SymbolKind.Field } member
                    ? KnownTypeOfSymbol(member)
                    : InferredType.Unknown;
            case TypeKind.Module when receiver.Module?.FindProperty(name) is { } property:
                return property.Members is { } module
                    ? new InferredType(TypeKind.Module, Module: module)
                    : TypeOfResult(property.Returns, receiver);
            default:
                return InferredType.Unknown;
        }
    }

    private InferredType KnownResult(CallExpr call)
    {
        NativeMethod? native = call.Callee switch
        {
            GetExpr { Optional: false } get
                when NativeTypeOf(KnownTypeOf(get.Object)) is { } type => NativeMember(
                type,
                get.Name.Lexeme
            ),
            VariableExpr variable when SymbolFor(variable.Name) == null => FindBuiltin(
                variable.Name.Lexeme
            )?.Function,
            _ => null,
        };

        if (native != null)
        {
            InferredType receiver = call.Callee is GetExpr receiverGet
                ? KnownTypeOf(receiverGet.Object)
                : InferredType.Unknown;
            return native.ReturnsObject is { } members
                ? new InferredType(TypeKind.Module, Module: members.Value)
                : TypeOfResult(native.Returns, receiver);
        }

        return KnownResultOf(KnownTypeOf(call.Callee));
    }

    /// <summary>What calling a known function gives: its return hint, or the type all its returns agree on.</summary>
    private InferredType KnownResultOf(InferredType callee)
    {
        if (callee.Kind == TypeKind.Class)
            return callee.Symbol?.Kind == SymbolKind.Enum
                ? InferredType.Unknown
                : new InferredType(TypeKind.Instance, callee.Symbol);

        if (callee is { Kind: TypeKind.HintedFunction, Hinted: { } hinted })
            return TypeInHint(hinted.Result);

        if (callee is not { Kind: TypeKind.Function, Symbol: { } function })
            return InferredType.Unknown;

        if (ServiceOf(function.Declaration) is var owner && owner != this)
            return owner.KnownResultOf(callee);

        if (IsGenerator(callee))
            return GeneratorType;

        if (function.Hint != null)
            return TypeOfHint(function.Hint);

        if (function.Returns.Count == 0 || !inferring.Add(function))
            return InferredType.Unknown;

        try
        {
            InferredType first = KnownTypeOf(function.Returns[0]);
            return function.Returns.Skip(1).All(r => Same(KnownTypeOf(r), first))
                ? first
                : InferredType.Unknown;
        }
        finally
        {
            inferring.Remove(function);
        }
    }

    /// <summary>True for a variable, parameter or function given another value after its declaration: "x = ...", "x += ...", "x++".</summary>
    private bool IsReassigned(Symbol symbol)
    {
        if (reassigned == null)
        {
            reassigned = [];
            for (int i = 0; i < tokens.Count; i++)
            {
                Token token = tokens[i];
                if (
                    token.Type != TokenType.IDENTIFIER
                    || symbols.SymbolAt(token) is not { } named
                    || ReferenceEquals(named.Declaration, token)
                )
                    continue;

                bool assigned =
                    i + 1 < tokens.Count
                    && tokens[i + 1].Type
                        is TokenType.EQUAL
                            or TokenType.PLUS_EQUAL
                            or TokenType.MINUS_EQUAL
                            or TokenType.STAR_EQUAL
                            or TokenType.SLASH_EQUAL
                            or TokenType.PERCENT_EQUAL
                            or TokenType.STAR_STAR_EQUAL
                            or TokenType.QUESTION_QUESTION_EQUAL
                            or TokenType.AMPERSAND_EQUAL
                            or TokenType.BAR_EQUAL
                            or TokenType.LESS_LESS_EQUAL
                            or TokenType.GREATER_GREATER_EQUAL
                            or TokenType.PLUS_PLUS
                            or TokenType.MINUS_MINUS;
                bool prefixed =
                    i > 0 && tokens[i - 1].Type is TokenType.PLUS_PLUS or TokenType.MINUS_MINUS;
                if (assigned || prefixed)
                    reassigned.Add(named);
            }
        }

        return reassigned.Contains(symbol);
    }
}
