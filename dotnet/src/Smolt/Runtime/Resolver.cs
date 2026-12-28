using Smolt.Ast;
using Smolt.Parser;
using Smolt.Tooling;

namespace Smolt.Runtime;

/// <summary>
/// Static pass between parsing and interpreting. Checks scope rules and records,
/// on the AST, where every local variable lives: each scope node gets a SlotCount,
/// each local declaration a Slot, and each reference a (Depth, Slot) pair. The
/// interpreter's environments mirror these scopes exactly, so any scope pushed here
/// must have a matching Environment created at runtime.
/// When given a <see cref="SymbolTable"/>, also records declarations, scopes and
/// references for editor tooling.
/// </summary>
public class Resolver(IReporter reporter, SymbolTable? symbols = null)
    : IExprVisitor<object?>,
        IStmtVisitor<object?>
{
    private sealed class Scope(SymbolScope? symbolScope)
    {
        public readonly Dictionary<string, (int Slot, bool Defined)> Names = new();
        public readonly Dictionary<string, Symbol> Symbols = new();
        public readonly SymbolScope? SymbolScope = symbolScope;
        public int SlotCount;

        // The names declared with 'const' in this scope.
        public readonly HashSet<string> Constants = [];
    }

    private readonly List<Scope> scopes = [];
    private FunctionType currentFunction = FunctionType.None;
    private ClassType currentClass = ClassType.None;

    // In a static method 'self' is the class, so 'self.x = ...' doesn't declare a field.
    private bool inStaticMethod;

    // The slot names of the scope EndScope last closed, for the node that scope belongs to.
    private string[] endedScopeNames = [];
    private int loopDepth;

    // The labels of the loops around the code being resolved in this function, innermost last (null for none).
    private List<string?> loopLabels = [];

    // The statements being resolved, outermost first, and where the current function's begin:
    // a yield marks those from there on as holding one (Stmt.HasYield).
    private readonly List<Stmt> statementPath = [];
    private int functionPathStart;
    private IFunctionNode? currentFunctionNode;

    // The current function's returns with a value, refused if a yield makes it a generator.
    private List<Token> valueReturns = [];

    // Tooling only: the function whose returns are being collected, and the class being resolved.
    private Symbol? currentFunctionSymbol;
    private Symbol? currentClassSymbol;
    private ClassStmt? currentClassStmt;

    // Set while the names of a 'const' declaration are declared.
    private bool declaringConst;

    // Globals declared with 'const', and every assignment to a global, checked against them once
    // the file is resolved, since a function may assign a global declared further down.
    private readonly HashSet<string> globalConstants = [];
    private readonly List<Token> globalAssignments = [];

    // The global names this file uses, numbered in order of first use: a global reference's Slot.
    private readonly Dictionary<string, int> globalNumbers = new();

    /// <summary>How many global names the statements resolved so far use: the cells a run needs.</summary>
    public int GlobalCount => globalNumbers.Count;

    public void Resolve(List<Stmt> statements)
    {
        bool topLevel = scopes.Count == 0;
        if (!topLevel)
            DeclareFunctionsAhead(statements);
        Token? jump = null;
        foreach (Stmt statement in statements)
        {
            // Functions are declared ahead, so one written after a return can still be called.
            if (jump != null && statement is not FunctionStmt)
            {
                symbols?.AddUnreachable(jump, statement);
                jump = null;
            }

            Resolve(statement);
            jump = statement switch
            {
                ReturnStmt returned => returned.Keyword,
                ThrowStmt thrown => thrown.Keyword,
                BreakStmt broken => broken.Keyword,
                ContinueStmt continued => continued.Keyword,
                FunctionStmt => jump,
                _ => null,
            };
        }

        if (!topLevel)
            return;

        foreach (Token name in globalAssignments)
        {
            if (globalConstants.Contains(name.Lexeme))
                Error(name, ConstantAssigned(name));
        }

        globalAssignments.Clear();
    }

    private static string ConstantAssigned(Token name) =>
        $"'{name.Lexeme}' is a constant, so it can't be assigned.";

    /// <summary>An assignment to a name, as '=', '+=' or '++': an error if it is a constant.</summary>
    private void CheckAssignable(Token name)
    {
        for (int depth = 0; depth < scopes.Count; depth++)
        {
            Scope scope = scopes[scopes.Count - 1 - depth];
            if (scope.Names.ContainsKey(name.Lexeme))
            {
                if (scope.Constants.Contains(name.Lexeme))
                    Error(name, ConstantAssigned(name));
                return;
            }
        }

        globalAssignments.Add(name);
    }

    public object? VisitAssignment(AssignmentExpr assignment)
    {
        CheckAssignable(assignment.Name);
        Resolve(assignment.Value);
        ResolveLocal(assignment, assignment.Name);
        return null;
    }

    public object? VisitBinary(BinaryExpr binary)
    {
        Resolve(binary.Left);
        // `x is number` names a type, not a variable.
        if (binary.BuiltinType != null)
            symbols?.AddBuiltinType(binary.Right);
        else
            Resolve(binary.Right);
        return null;
    }

    public object? VisitLogical(LogicalExpr logical)
    {
        Resolve(logical.Left);
        Resolve(logical.Right);
        return null;
    }

    public object? VisitGrouping(GroupingExpr grouping)
    {
        Resolve(grouping.Expression);
        return null;
    }

    public object? VisitCompoundAssign(CompoundAssignExpr compound)
    {
        if (compound.Target is VariableExpr variable)
            CheckAssignable(variable.Name);
        Resolve(compound.Value);
        Resolve(compound.Target);
        MarkUpdate(compound.Target);
        return null;
    }

    /// <summary>For tooling: 'a.b += 1' and 'a.b++' write the member as well as reading it.</summary>
    private void MarkUpdate(Expr target)
    {
        if (target is GetExpr get)
            symbols?.MarkUpdate(get.Name);
        else if (target is SuperExpr super)
            symbols?.MarkUpdate(super.Method);
    }

    public object? VisitConditional(ConditionalExpr conditional)
    {
        Resolve(conditional.Condition);
        Resolve(conditional.ThenValue);
        Resolve(conditional.ElseValue);
        return null;
    }

    public object? VisitLiteral(LiteralExpr literal) => null;

    public object? VisitError(ErrorExpr error) => null;

    public object? VisitUnary(UnaryExpr unary)
    {
        Resolve(unary.Right);
        if (unary.Operator.Type is TokenType.PLUS_PLUS or TokenType.MINUS_MINUS)
        {
            MarkUpdate(unary.Right);
            if (unary.Right is VariableExpr variable)
                CheckAssignable(variable.Name);
        }
        return null;
    }

    public object? VisitVariable(VariableExpr variable)
    {
        if (
            scopes.Count > 0
            && scopes[^1].Names.TryGetValue(variable.Name.Lexeme, out var local)
            && !local.Defined
        )
        {
            Error(variable.Name, "Can't read local variable in its own initializer.");
        }

        ResolveLocal(variable, variable.Name);
        return null;
    }

    public object? VisitCall(CallExpr call)
    {
        Resolve(call.Callee);

        foreach (Expr argument in call.Arguments)
            Resolve(argument);
        foreach (Token? name in call.Names ?? [])
        {
            if (name != null)
                symbols?.AddArgumentName(name);
        }

        symbols?.AddCall(call);
        return null;
    }

    public object? VisitLambda(LambdaExpression lambda)
    {
        lambda.SlotCount = ResolveFunctionBody(
            lambda,
            lambda.Body,
            FunctionType.Function,
            lambda.Span,
            null
        );
        lambda.SlotNames = endedScopeNames;
        return null;
    }

    public object? VisitGet(GetExpr getExpr)
    {
        Resolve(getExpr.Object);
        getExpr.InsideClass = currentClassStmt;
        symbols?.AddMemberAccess(new MemberAccess(getExpr.Name, getExpr.Object, false));
        return null;
    }

    public object? VisitSpread(SpreadExpr spread)
    {
        Resolve(spread.Value);
        return null;
    }

    public object? VisitOptionalChain(OptionalChainExpr chain)
    {
        Resolve(chain.Expression);
        return null;
    }

    public object? VisitIndex(IndexExpr indexExpr)
    {
        Resolve(indexExpr.Object);
        Resolve(indexExpr.Index);
        return null;
    }

    public object? VisitIndexSet(IndexSetExpr indexSet)
    {
        Resolve(indexSet.Value);
        Resolve(indexSet.Object);
        Resolve(indexSet.Index);
        symbols?.AddIndexWrite(indexSet);
        return null;
    }

    public object? VisitSet(SetExpr setExpr)
    {
        Resolve(setExpr.Value);
        Resolve(setExpr.Object);
        setExpr.InsideClass = currentClassStmt;

        if (symbols != null)
        {
            // 'self.area = v' runs the class's own setter (or fails on a getter), so it isn't a field.
            if (
                setExpr.Object is ThisExpr
                && currentClassSymbol != null
                && !inStaticMethod
                && currentClassStmt?.Methods.Exists(m =>
                    m.Name.Lexeme == setExpr.Name.Lexeme
                    && !m.IsStatic
                    && (m.IsGetter || m.IsSetter)
                ) != true
            )
                RecordField(currentClassSymbol, setExpr);

            symbols.AddMemberAccess(
                new MemberAccess(setExpr.Name, setExpr.Object, false, IsWrite: true)
            );
        }

        return null;
    }

    public object? VisitThis(ThisExpr thisExpr)
    {
        if (currentClass == ClassType.None)
        {
            Error(thisExpr.Keyword, "Can't use 'self' outside of a class.");
            return null;
        }

        ResolveLocal(thisExpr, thisExpr.Keyword);
        return null;
    }

    public object? VisitSuper(SuperExpr superExpr) => ResolveSuper(superExpr, isWrite: false);

    public object? VisitSuperSet(SuperSetExpr superSet)
    {
        Resolve(superSet.Value);
        return ResolveSuper(superSet.Target, isWrite: true);
    }

    private object? ResolveSuper(SuperExpr superExpr, bool isWrite)
    {
        if (currentClass == ClassType.None)
        {
            Error(superExpr.Keyword, "Can't use 'base' outside of a class.");
            return null;
        }

        if (currentClass != ClassType.Subclass)
        {
            Error(superExpr.Keyword, "Can't use 'base' in a class with no superclass.");
            return null;
        }

        ResolveLocal(superExpr, superExpr.Keyword);

        if (currentClassStmt?.Superclass != null)
            symbols?.AddMemberAccess(
                new MemberAccess(superExpr.Method, currentClassStmt.Superclass, true, isWrite)
            );

        return null;
    }

    public object? VisitList(ListExpr listExpr)
    {
        foreach (Expr expr in listExpr.Items)
            Resolve(expr);

        return null;
    }

    public object? VisitMap(MapExpr mapExpr)
    {
        symbols?.AddMapLiteral(mapExpr);
        foreach (MapEntry entry in mapExpr.Entries)
            ResolveEntry(entry);

        return null;
    }

    private void ResolveEntry(MapEntry entry)
    {
        if (entry.IsShorthand)
            symbols?.AddShorthand(entry.Name!);
        else if (entry.Name != null)
            symbols?.AddMapKey(entry.Name);

        // { count: 1 }: m.count is then the map's count, not the key, so say so when it runs too.
        if (
            entry is { KeyToken: { } token, Key: LiteralExpr { Value: { IsStr: true } key } }
            && Library.Map.Has(key.GetString())
        )
            reporter.Report(
                new Diagnostic(
                    DiagnosticKind.Semantic,
                    token.Line,
                    token.Column,
                    token.Lexeme.Length,
                    MethodNamedKeyMessage(key.GetString()),
                    $" at '{token.Lexeme}'"
                )
                {
                    IsWarning = true,
                }
            );
        Resolve(entry.Key);
        if (!entry.IsSpread && !entry.IsElement)
            Resolve(entry.Value);
    }

    /// <summary>A for in a list or map literal: its collection outside, its variables in a scope of their own around the element.</summary>
    public object? VisitForElement(ForElement element)
    {
        Resolve(element.Collection);

        BeginScope(ScopeKind.Block, element.Span);
        declaringConst = element.IsConst;
        if (element.Position != null)
        {
            DeclarePattern(element.Position);
            DefinePattern(element.Position);
        }
        DeclarePattern(element.Target);
        DefinePattern(element.Target);
        declaringConst = false;
        MarkLoopVariable(element.Position, element.Collection, LoopPart.Position);
        MarkLoopVariable(
            element.Target,
            element.Collection,
            element.Position == null ? LoopPart.Item : LoopPart.Value
        );
        openForIns.Add(element);
        Resolve(element.Body);
        openForIns.RemoveAt(openForIns.Count - 1);
        element.SlotCount = EndScope();
        element.SlotNames = endedScopeNames;
        return null;
    }

    public object? VisitIfElement(IfElement element)
    {
        Resolve(element.Condition);
        Resolve(element.Then);
        if (element.Otherwise != null)
            Resolve(element.Otherwise);
        return null;
    }

    public object? VisitMapEntryElement(MapEntryElement element)
    {
        ResolveEntry(element.Entry);
        return null;
    }

    public object? VisitReturn(ReturnStmt returnStatement)
    {
        if (currentFunction == FunctionType.None)
        {
            Error(returnStatement.Keyword, "Can't return from top-level code.");
            return null;
        }

        if (returnStatement.Value != null)
        {
            valueReturns.Add(returnStatement.Keyword);
            if (currentFunction == FunctionType.Initializer)
                Error(returnStatement.Keyword, "Can't return a value from an initializer.");

            Resolve(returnStatement.Value);
            returnStatement.Check =
                currentFunctionNode?.ReturnHint is { } hint && hint.Text != "any"
                    ? new ReturnCheck(
                        hint,
                        currentFunctionNode is FunctionStmt named ? named.Name.Lexeme : "lambda",
                        scopes.Count - functionScopeStart
                    )
                    : null;
            currentFunctionSymbol?.Returns.Add(returnStatement.Value);
            if (currentFunctionSymbol?.Hint != null)
                symbols?.AddHintedReturn(currentFunctionSymbol, returnStatement);
        }

        return null;
    }

    // Local functions declared ahead of the statements of their block (DeclareFunctionsAhead),
    // with their symbols, until their own statement is resolved.
    private readonly Dictionary<FunctionStmt, Symbol?> declaredAhead = new(
        ReferenceEqualityComparer.Instance
    );

    /// <summary>
    /// Declares the functions directly in a block before any of its statements is resolved, so
    /// local functions may call each other whichever comes first, as global ones may. Each is
    /// still only set when its statement runs.
    /// </summary>
    private void DeclareFunctionsAhead(List<Stmt> statements)
    {
        foreach (Stmt statement in statements)
        {
            if (statement is FunctionStmt function)
                declaredAhead[function] = DeclareFunction(function);
        }
    }

    private Symbol? DeclareFunction(FunctionStmt function)
    {
        function.Slot = Declare(function.Name);
        Define(function.Name);
        return Record(
            function.Name,
            SymbolKind.Function,
            $"fun {function.Name.Lexeme}{ParameterList(function)}",
            parameters: ParameterNames(function),
            hint: function.ReturnHint,
            function: function
        );
    }

    public object? VisitFunction(FunctionStmt function)
    {
        if (!declaredAhead.Remove(function, out Symbol? symbol))
            symbol = DeclareFunction(function);

        function.SlotCount = ResolveFunctionBody(
            function,
            function.Body,
            FunctionType.Function,
            function.Span,
            symbol
        );
        function.SlotNames = endedScopeNames;
        return null;
    }

    public object? VisitBreak(BreakStmt breakStmt)
    {
        if (loopDepth == 0)
            Error(breakStmt.Keyword, "Can't break outside of a for / while loop.");
        else
            CheckLabel(breakStmt.Label, "break");

        return null;
    }

    public object? VisitContinue(ContinueStmt continueStmt)
    {
        if (loopDepth == 0)
            Error(continueStmt.Keyword, "Can't continue outside of a for / while loop.");
        else
            CheckLabel(continueStmt.Label, "continue");

        return null;
    }

    public object? VisitIfStmt(IfStmt ifStatement)
    {
        Resolve(ifStatement.Condition);
        Resolve(ifStatement.ThenBranch);

        if (ifStatement.ElseBranch != null)
            Resolve(ifStatement.ElseBranch);

        return null;
    }

    public object? VisitFor(ForStatement forStatement)
    {
        BeginScope(ScopeKind.Block, forStatement.Span);

        if (forStatement.Initializer != null)
            Resolve(forStatement.Initializer);

        if (forStatement.Condition != null)
            Resolve(forStatement.Condition);

        if (forStatement.Increment != null)
            Resolve(forStatement.Increment);

        ResolveLoopBody(forStatement.Body, forStatement.Label);

        forStatement.SlotCount = EndScope();
        forStatement.SlotNames = endedScopeNames;
        return null;
    }

    public object? VisitForIn(ForInStmt forIn)
    {
        // The collection is evaluated once, outside the loop's scope.
        Resolve(forIn.Collection);

        BeginScope(ScopeKind.Block, forIn.Span);
        declaringConst = forIn.IsConst;
        if (forIn.Position != null)
        {
            DeclarePattern(forIn.Position);
            DefinePattern(forIn.Position);
        }
        DeclarePattern(forIn.Target);
        DefinePattern(forIn.Target);
        declaringConst = false;
        MarkLoopVariable(forIn.Position, forIn.Collection, LoopPart.Position);
        MarkLoopVariable(
            forIn.Target,
            forIn.Collection,
            forIn.Position == null ? LoopPart.Item : LoopPart.Value
        );
        openForIns.Add(forIn);
        ResolveLoopBody(forIn.Body, forIn.Label);
        openForIns.RemoveAt(openForIns.Count - 1);
        forIn.SlotCount = EndScope();
        forIn.SlotNames = endedScopeNames;
        return null;
    }

    public object? VisitLetPattern(LetPatternStmt letPattern)
    {
        declaringConst = letPattern.IsConst;
        DeclarePattern(letPattern.Pattern);
        declaringConst = false;
        Resolve(letPattern.Initializer);
        declaringConst = letPattern.IsConst;
        DefinePattern(letPattern.Pattern);
        declaringConst = false;
        return null;
    }

    public object? VisitImport(ImportStmt import)
    {
        if (scopes.Count > 0)
            Error(import.Keyword, "An import must be at the top level of a script.");

        import.Slot = Declare(import.Alias);
        Define(import.Alias);

        string path = import.Path.Literal?.AsString() ?? "";
        if (import.DotNet != null)
            Record(
                import.Alias,
                SymbolKind.Module,
                $"import dotnet \"{path}\" as {import.Alias.Lexeme}",
                dotNetNamespace: path
            );
        else
            Record(
                import.Alias,
                SymbolKind.Module,
                $"import \"{path}\" as {import.Alias.Lexeme}",
                importPath: path
            );
        return null;
    }

    public object? VisitYield(YieldStmt yieldStmt)
    {
        if (yieldStmt.Value != null)
            Resolve(yieldStmt.Value);

        if (currentFunction == FunctionType.None || currentFunctionNode == null)
        {
            Error(yieldStmt.Keyword, "Can't yield from top-level code: only a function can.");
            return null;
        }

        if (currentFunction == FunctionType.Initializer)
            Error(yieldStmt.Keyword, "An initializer can't yield.");

        currentFunctionNode.IsGenerator = true;
        for (int i = functionPathStart; i < statementPath.Count; i++)
            statementPath[i].HasYield = true;
        return null;
    }

    public object? VisitThrow(ThrowStmt throwStmt)
    {
        Resolve(throwStmt.Value);
        return null;
    }

    public object? VisitTry(TryStmt tryStmt)
    {
        Resolve(tryStmt.Body);
        foreach (CatchClause clause in tryStmt.Catches)
            ResolveCatch(clause);
        if (tryStmt.FinallyBody != null)
            Resolve(tryStmt.FinallyBody);

        return null;
    }

    private void ResolveCatch(CatchClause clause)
    {
        if (clause.Name is not { } name)
        {
            Resolve(clause.Body);
            return;
        }

        // Resolved where the try is, as the interpreter reads the type before making the scope.
        ResolveHint(clause.Type);

        // Matches the one-slot environment holding the error, created by the interpreter.
        BeginScope(ScopeKind.Block, clause.Body.Span);
        Declare(name);
        Define(name);
        string written = clause.Type == null ? name.Lexeme : $"{name.Lexeme}: {clause.Type.Text}";
        if (
            Record(name, SymbolKind.Variable, $"catch ({written})", hint: clause.Type) is { } caught
        )
            caught.IsCaughtError = true;
        if (clause.Guard != null)
            Resolve(clause.Guard);
        Resolve(clause.Body);
        EndScope();
    }

    public object? VisitDestructureAssign(DestructureAssignExpr destructure)
    {
        Resolve(destructure.Value);
        foreach (Token key in destructure.RenamedKeys)
            symbols?.AddMapKey(key);
        foreach (Token key in destructure.ShorthandKeys)
            symbols?.AddShorthand(key);
        foreach (Expr assignment in destructure.Assignments)
            Resolve(assignment);
        return null;
    }

    public object? VisitDestructuredItem(DestructuredItemExpr item) => null;

    public object? VisitMatch(MatchStmt match)
    {
        ResolveMatch(match.Subject, match.Arms);
        return null;
    }

    public object? VisitMatch(MatchExpr match)
    {
        ResolveMatch(match.Subject, match.Arms);
        symbols?.AddMatch(match);
        return null;
    }

    private void ResolveMatch(Expr subject, List<MatchArm> arms)
    {
        Resolve(subject);

        foreach (MatchArm arm in arms)
        {
            BeginScope(ScopeKind.Block, arm.Span);
            DeclarePattern(arm.Pattern);
            DefinePattern(arm.Pattern);
            if (arm.Guard != null)
                Resolve(arm.Guard);
            if (arm.Body != null)
                Resolve(arm.Body);
            if (arm.Value != null)
                Resolve(arm.Value);
            arm.SlotCount = EndScope();
            arm.SlotNames = endedScopeNames;
        }
    }

    /// <summary>Declares the names a pattern binds, and resolves the classes it tests for.</summary>
    private void DeclarePattern(Pattern pattern)
    {
        switch (pattern)
        {
            case BindingPattern binding:
                binding.Slot = Declare(binding.Name);
                break;
            case ListPattern list:
                foreach (Pattern item in list.Items)
                    DeclarePattern(item);
                if (list.Rest != null)
                    DeclarePattern(list.Rest);
                break;
            case MapPattern map:
                foreach (MapPatternEntry entry in map.Entries)
                {
                    // A renamed key is a key, not a use of a variable.
                    Pattern target = entry.Value is DefaultPattern { Inner: var inner }
                        ? inner
                        : entry.Value;
                    if (
                        target is BindingPattern { Name: var bound }
                        && ReferenceEquals(bound, entry.Key)
                    )
                        symbols?.AddShorthand(entry.Key);
                    else
                        symbols?.AddMapKey(entry.Key);
                    DeclarePattern(entry.Value);
                }
                if (map.Rest != null)
                    DeclarePattern(map.Rest);
                break;
            case ClassPattern @class:
                if (@class is { BuiltinType: not null, Fields: null })
                    symbols?.AddBuiltinType(@class.Type);
                else
                    Resolve(@class.Type);
                foreach (Pattern field in @class.Fields ?? [])
                    DeclarePattern(field);
                DeclarePattern(@class.Inner);
                break;
            case ValuePattern value:
                Resolve(value.Value);
                break;
            case AlternativesPattern alternatives:
                foreach (Pattern alternative in alternatives.Alternatives)
                    DeclarePattern(alternative);
                break;
            case DefaultPattern withDefault:
                DeclarePattern(withDefault.Inner);
                break;
        }
    }

    /// <summary>For tooling: a loop variable named by itself is typed from what the loop goes over.</summary>
    private void MarkLoopVariable(Pattern? pattern, Expr collection, LoopPart part)
    {
        if (pattern is BindingPattern binding && symbols?.SymbolAt(binding.Name) is { } symbol)
        {
            symbol.LoopOver = collection;
            symbol.LoopPart = part;
        }
    }

    private void DefinePattern(Pattern pattern)
    {
        switch (pattern)
        {
            case BindingPattern binding:
                Define(binding.Name);
                Record(
                    binding.Name,
                    SymbolKind.Variable,
                    $"{(declaringConst ? "const" : "let")} {binding.Name.Lexeme}"
                );
                break;
            case ListPattern list:
                foreach (Pattern item in list.Items)
                    DefinePattern(item);
                if (list.Rest != null)
                    DefinePattern(list.Rest);
                break;
            case MapPattern map:
                foreach (MapPatternEntry entry in map.Entries)
                    DefinePattern(entry.Value);
                if (map.Rest != null)
                    DefinePattern(map.Rest);
                break;
            case ClassPattern @class:
                foreach (Pattern field in @class.Fields ?? [])
                    DefinePattern(field);
                DefinePattern(@class.Inner);
                break;
            case DefaultPattern withDefault:
                // The names before it are bound by now, so the default may use them.
                Resolve(withDefault.Value);
                DefinePattern(withDefault.Inner);
                break;
        }
    }

    public object? VisitWhile(WhileStmt whileStatement)
    {
        Resolve(whileStatement.Condition);
        ResolveLoopBody(whileStatement.Body, whileStatement.Label);
        return null;
    }

    public object? VisitBlock(BlockStmt block)
    {
        BeginScope(ScopeKind.Block, block.Span);
        Resolve(block.Statements);
        block.SlotCount = EndScope();
        block.SlotNames = endedScopeNames;
        return null;
    }

    public object? VisitVar(VarStmt var)
    {
        declaringConst = var.IsConst;
        var.Slot = Declare(var.Name);
        declaringConst = false;
        ResolveHint(var.Hint);

        if (var.Initializer != null)
            Resolve(var.Initializer);

        Define(var.Name);
        Record(
            var.Name,
            SymbolKind.Variable,
            $"{(var.IsConst ? "const" : "let")} {var.Name.Lexeme}{HintText(var.Hint)}",
            var.Initializer,
            hint: var.Hint
        );
        return null;
    }

    public object? VisitExpression(ExpressionStmt expression)
    {
        Resolve(expression.Expr);
        return null;
    }

    public object? VisitClass(ClassStmt @class)
    {
        ClassType enclosingClass = currentClass;
        Symbol? enclosingClassSymbol = currentClassSymbol;
        ClassStmt? enclosingClassStmt = currentClassStmt;
        currentClass = ClassType.Class;

        @class.Slot = Declare(@class.Name);
        Define(@class.Name);
        if (@class.DataKeyword != null)
            symbols?.AddDataKeyword(@class.DataKeyword);
        if (@class.WithKeyword != null)
            symbols?.AddTraitKeyword(@class.WithKeyword);
        List<Token> traitNames =
        [
            .. @class.Traits.Select(t => t is GetExpr get ? get.Name : ((VariableExpr)t).Name),
        ];
        string traitText =
            traitNames.Count == 0
                ? ""
                : " with " + string.Join(", ", traitNames.Select(t => t.Lexeme));
        Symbol? classSymbol = Record(
            @class.Name,
            SymbolKind.Class,
            (
                @class.IsData ? $"data class {@class.Name.Lexeme}{ParameterList(@class.Methods[0])}"
                : @class.Superclass == null ? $"class {@class.Name.Lexeme}"
                : $"class {@class.Name.Lexeme} < {@class.Superclass.Name.Lexeme}"
            ) + traitText,
            superclass: @class.Superclass?.Name,
            traits: @class.Traits
        );

        if (@class.Superclass != null)
        {
            if (@class.Name.Lexeme == @class.Superclass.Name.Lexeme)
                Error(@class.Superclass.Name, "A class can't inherit from itself.");

            currentClass = ClassType.Subclass;
            Resolve(@class.Superclass);
        }

        foreach (Expr trait in @class.Traits)
        {
            Resolve(trait);
            if (trait is VariableExpr named && named.Name.Lexeme == @class.Name.Lexeme)
                Error(named.Name, "A class can't take itself as a trait.");
        }

        if (@class.Superclass != null)
        {
            // Matches the one-slot environment holding 'base' created by the interpreter.
            BeginScope(ScopeKind.Base, @class.Span);
            DeclareDefined("base");
        }

        // Matches the one-slot environment holding 'self' created by SmoltFunction.Bind.
        BeginScope(ScopeKind.Class, @class.Span, classSymbol);
        DeclareDefined("self");
        currentClassSymbol = classSymbol;
        currentClassStmt = @class;

        if (@class.IsData && classSymbol != null)
        {
            DeclareDataFields(@class.Methods[0], classSymbol);

            // with(changes), which every data class has: found as a method, typed as the class.
            classSymbol.Members.Add(
                new Symbol
                {
                    Name = "with",
                    Kind = SymbolKind.Method,
                    Declaration = @class.DataKeyword!,
                    Signature =
                        $"method {@class.Name.Lexeme}.with(changes: map): {@class.Name.Lexeme}",
                    Parameters = ["changes: map"],
                    Hint = new TypeHint(new VariableExpr(@class.Name), @class.Name.Lexeme),
                    Owner = classSymbol,
                }
            );
        }

        if (@class.FieldInitializer is { } fields)
        {
            DeclareFields(@class, classSymbol);
            fields.SlotCount = ResolveFunctionBody(
                fields,
                fields.Body,
                FunctionType.Method,
                fields.Span,
                null
            );
            fields.SlotNames = endedScopeNames;
        }

        foreach (FunctionStmt method in @class.Methods)
        {
            Symbol? methodSymbol = classSymbol == null ? null : RecordMethod(classSymbol, method);
            if (method.SetKeyword != null)
                symbols?.AddSetKeyword(method.SetKeyword);

            if (method.Name.Lexeme == "init" && method.IsStatic)
                Error(method.Name, "An initializer can't be static.");
            else if (method.Name.Lexeme == "init" && method.IsGetter)
                Error(method.Name, "An initializer can't be a getter.");
            else if (method.Name.Lexeme == "init" && method.IsSetter)
                Error(method.Name, "An initializer can't be a setter.");

            FunctionType type =
                method.Name.Lexeme == "init"
                && !method.IsStatic
                && !method.IsGetter
                && !method.IsSetter
                    ? FunctionType.Initializer
                    : FunctionType.Method;
            bool enclosingStatic = inStaticMethod;
            inStaticMethod = method.IsStatic;
            method.SlotCount = ResolveFunctionBody(
                method,
                method.Body,
                type,
                method.Span,
                methodSymbol
            );
            method.SlotNames = endedScopeNames;
            inStaticMethod = enclosingStatic;
        }

        EndScope();

        if (@class.Superclass != null)
            EndScope();

        currentClass = enclosingClass;
        currentClassSymbol = enclosingClassSymbol;
        currentClassStmt = enclosingClassStmt;
        return null;
    }

    /// <summary>
    /// Checks the fields declared in a class body and records them for tooling, ahead of the
    /// methods, so 'self.balance = ...' in a method assigns the declared field.
    /// </summary>
    private void DeclareFields(ClassStmt @class, Symbol? classSymbol)
    {
        HashSet<string> seen = [];
        foreach (FieldStmt field in @class.Fields)
        {
            string name = field.Name.Lexeme;
            if (!seen.Add(name))
                Error(field.Name, $"The class already has a field '{name}'.");
            else if (@class.Methods.Find(m => m.Name.Lexeme == name && !m.IsStatic) is { } method)
                Error(
                    field.Name,
                    $"'{name}' is already a {(method.IsGetter ? "getter" : method.IsSetter ? "setter" : "method")} of {@class.Name.Lexeme}, so it can't be a field too."
                );

            if (classSymbol == null || classSymbol.Fields.Exists(f => f.Name == name))
                continue;

            Symbol symbol = new()
            {
                Name = name,
                Kind = SymbolKind.Field,
                Declaration = field.Name,
                Signature = $"field {classSymbol.Name}.{name}{HintText(field.Hint)}",
                Owner = classSymbol,
                Hint = field.Hint,
                Initializer = field.Value,
            };
            if (field.Value != null)
                symbol.Assignments.Add(field.Value);
            classSymbol.Fields.Add(symbol);
            symbols!.AddReference(field.Name, symbol);
        }
    }

    /// <summary>A data class's fields, as written after its name, recorded for tooling with their hints.</summary>
    private void DeclareDataFields(FunctionStmt init, Symbol classSymbol)
    {
        for (int i = 0; i < init.DataFields.Count; i++)
        {
            Token name = init.DataFields[i];
            if (classSymbol.Fields.Exists(f => f.Name == name.Lexeme))
                continue;

            TypeHint? hint = init.ParameterHints.ElementAtOrDefault(i);
            Symbol symbol = new()
            {
                Name = name.Lexeme,
                Kind = SymbolKind.Field,
                Declaration = name,
                Signature = $"field {classSymbol.Name}.{name.Lexeme}{HintText(hint)}",
                Owner = classSymbol,
                Hint = hint,
                Initializer = ((FieldStmt)init.Body[i]).Value,
            };
            symbol.Assignments.Add(((FieldStmt)init.Body[i]).Value!);
            classSymbol.Fields.Add(symbol);
            symbols!.AddReference(name, symbol);
        }
    }

    public object? VisitField(FieldStmt field)
    {
        ResolveHint(field.Hint);
        if (field.Value != null)
            Resolve(field.Value);
        return null;
    }

    /// <summary>
    /// An enum binds its name as a class does; its members are values, not variables, so they
    /// need no slots. For tooling, the members are recorded as the enum symbol's members.
    /// </summary>
    public object? VisitUsing(UsingStmt usingStmt)
    {
        symbols?.AddUsingKeyword(usingStmt.Keyword);
        Resolve(usingStmt.Body);
        return null;
    }

    /// <summary>
    /// A trait: its defaults are resolved as methods, inside a scope holding 'self' (matching the
    /// one SmoltFunction.Bind makes), and its required methods just for their parameters' hints.
    /// </summary>
    public object? VisitTrait(TraitStmt trait)
    {
        trait.Slot = Declare(trait.Name);
        Define(trait.Name);
        symbols?.AddTraitKeyword(trait.Keyword);
        Symbol? traitSymbol = Record(
            trait.Name,
            SymbolKind.Class,
            $"trait {trait.Name.Lexeme}",
            isTrait: true
        );

        ClassType enclosingClass = currentClass;
        Symbol? enclosingClassSymbol = currentClassSymbol;
        ClassStmt? enclosingClassStmt = currentClassStmt;
        currentClass = ClassType.Class;
        BeginScope(ScopeKind.Class, trait.Span, traitSymbol);
        DeclareDefined("self");
        currentClassSymbol = traitSymbol;
        currentClassStmt = null;

        HashSet<string> seen = [];
        foreach (FunctionStmt method in trait.Methods)
        {
            if (!seen.Add(method.Name.Lexeme))
                Error(method.Name, $"The trait already has a '{method.Name.Lexeme}'.");
            if (method.Name.Lexeme == "init" && !method.IsRequired)
                Error(method.Name, "A trait can't give init; a class makes its own instances.");

            Symbol? methodSymbol =
                traitSymbol == null ? null : RecordMethod(traitSymbol, method, method.IsRequired);
            method.SlotCount = ResolveFunctionBody(
                method,
                method.Body,
                FunctionType.Method,
                method.Span,
                methodSymbol
            );
            method.SlotNames = endedScopeNames;
        }

        EndScope();
        currentClass = enclosingClass;
        currentClassSymbol = enclosingClassSymbol;
        currentClassStmt = enclosingClassStmt;
        return null;
    }

    public object? VisitEnum(EnumStmt @enum)
    {
        @enum.Slot = Declare(@enum.Name);
        Define(@enum.Name);
        symbols?.AddEnumKeyword(@enum.Keyword);
        Symbol? enumSymbol = Record(@enum.Name, SymbolKind.Enum, $"enum {@enum.Name.Lexeme}");
        if (enumSymbol == null)
            return null;

        foreach (EnumMemberNode member in @enum.Members)
        {
            Symbol memberSymbol = new()
            {
                Name = member.Name.Lexeme,
                Kind = SymbolKind.EnumMember,
                Declaration = member.Name,
                Signature =
                    $"{@enum.Name.Lexeme}.{member.Name.Lexeme} = {member.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                Owner = enumSymbol,
                IsStatic = true,
            };
            enumSymbol.Members.Add(memberSymbol);
            symbols!.AddReference(member.Name, memberSymbol);
        }

        return null;
    }

    private void Resolve(Stmt stmt)
    {
        Resolved?.Add(stmt);
        statementPath.Add(stmt);
        stmt.Accept(this);
        statementPath.RemoveAt(statementPath.Count - 1);
    }

    private void Resolve(Expr expr)
    {
        Resolved?.Add(expr);
        expr.Accept(this);
    }

    /// <summary>When set, every statement and expression resolved, for <see cref="ClosureCompiler"/>.</summary>
    internal List<object>? Resolved { get; init; }

    private void ResolveLoopBody(Stmt body, Token? label)
    {
        if (label != null)
        {
            symbols?.AddLabel(label);
            if (loopLabels.Contains(label.Lexeme))
                Error(label, $"'{label.Lexeme}' already labels a loop around this one.");
        }

        loopDepth++;
        loopLabels.Add(label?.Lexeme);
        Resolve(body);
        loopLabels.RemoveAt(loopLabels.Count - 1);
        loopDepth--;
    }

    /// <summary>"break outer": the label must be one of the loops around it, in this function.</summary>
    private void CheckLabel(Token? label, string keyword)
    {
        if (label == null)
            return;

        symbols?.AddLabel(label);
        if (!loopLabels.Contains(label.Lexeme))
            Error(label, $"There's no loop labelled '{label.Lexeme}' around this {keyword}.");
    }

    // The for-in loops being resolved, innermost last.
    private readonly List<IPassScope> openForIns = [];

    // How many scopes were open where the function being resolved was declared.
    private int functionScopeStart;

    /// <returns>The number of slots the function's environment needs.</returns>
    private int ResolveFunctionBody(
        IFunctionNode function,
        List<Stmt> body,
        FunctionType functionType,
        SourceSpan span,
        Symbol? symbol
    )
    {
        // A function or lambda made inside a for-in loop may keep its pass's variables.
        foreach (IPassScope forIn in openForIns)
            forIn.HasClosures = true;

        List<Token> parameters = function.Parameters;
        List<ParameterDefault?> defaults = function.Defaults;

        // Hints name types from outside the function, so a parameter can't hide one.
        foreach (TypeHint? hint in function.ParameterHints)
            ResolveHint(hint);
        ResolveHint(function.ReturnHint);
        function.HintedParameters = HintedParameters(function);
        function.RequiredCount = Parameters.FixedCount(
            parameters.Count,
            defaults,
            function.HasRest
        );

        FunctionType enclosingFunction = currentFunction;
        Symbol? enclosingFunctionSymbol = currentFunctionSymbol;
        int enclosingLoopDepth = loopDepth;
        List<string?> enclosingLoopLabels = loopLabels;
        int enclosingPathStart = functionPathStart;
        int enclosingScopeStart = functionScopeStart;
        IFunctionNode? enclosingFunctionNode = currentFunctionNode;
        List<Token> enclosingValueReturns = valueReturns;
        currentFunction = functionType;
        currentFunctionSymbol = symbol;
        loopDepth = 0;
        loopLabels = [];
        functionPathStart = statementPath.Count;
        functionScopeStart = scopes.Count;
        currentFunctionNode = function;
        valueReturns = [];
        function.IsGenerator = false;

        BeginScope(ScopeKind.Function, span, symbol);

        // A default is evaluated in the function's scope when the call leaves it out, so it can
        // use the parameters before it (but not its own).
        for (int i = 0; i < parameters.Count; i++)
        {
            Token param = parameters[i];
            Declare(param);
            if (i < defaults.Count && defaults[i] is { } defaultValue)
                Resolve(defaultValue.Value);
            Define(param);
            TypeHint? hint = function.ParameterHints.ElementAtOrDefault(i);
            Record(
                param,
                SymbolKind.Parameter,
                $"parameter {param.Lexeme}{HintText(hint)}",
                hint: hint
            );
        }

        Resolve(body);

        int slotCount = EndScope();

        if (function.IsGenerator)
            foreach (Token keyword in valueReturns)
                Error(
                    keyword,
                    "A generator can't return a value: 'return' on its own ends it, and 'yield' hands values on."
                );

        currentFunction = enclosingFunction;
        currentFunctionSymbol = enclosingFunctionSymbol;
        loopDepth = enclosingLoopDepth;
        loopLabels = enclosingLoopLabels;
        functionPathStart = enclosingPathStart;
        functionScopeStart = enclosingScopeStart;
        currentFunctionNode = enclosingFunctionNode;
        valueReturns = enclosingValueReturns;
        return slotCount;
    }

    private void ResolveLocal(VariableReference expr, Token name)
    {
        for (int depth = 0; depth < scopes.Count; depth++)
        {
            Scope scope = scopes[scopes.Count - 1 - depth];
            if (scope.Names.TryGetValue(name.Lexeme, out var local))
            {
                expr.Resolve(depth, local.Slot);
                if (symbols != null && scope.Symbols.TryGetValue(name.Lexeme, out Symbol? symbol))
                    symbols.AddReference(name, symbol);
                return;
            }
        }

        // Not found locally: global, numbered by name within this file.
        if (!globalNumbers.TryGetValue(name.Lexeme, out int number))
        {
            number = globalNumbers.Count;
            globalNumbers.Add(name.Lexeme, number);
        }

        expr.Resolve(-1, number);
        symbols?.AddGlobalReference(name);
    }

    private void BeginScope(ScopeKind kind, SourceSpan span, Symbol? owner = null)
    {
        SymbolScope? symbolScope = null;
        if (symbols != null)
        {
            SymbolScope parent = CurrentSymbolScope!;
            symbolScope = new SymbolScope(kind, span, parent) { Owner = owner };
            parent.Children.Add(symbolScope);
        }

        scopes.Add(new Scope(symbolScope));
    }

    private SymbolScope? CurrentSymbolScope =>
        scopes.Count == 0 ? symbols?.Global : scopes[^1].SymbolScope;

    /// <summary>Records a declaration in the symbol table, if one is being built.</summary>
    private Symbol? Record(
        Token name,
        SymbolKind kind,
        string signature,
        Expr? initializer = null,
        IReadOnlyList<string>? parameters = null,
        Token? superclass = null,
        IReadOnlyList<Expr>? traits = null,
        string? importPath = null,
        TypeHint? hint = null,
        IFunctionNode? function = null,
        string? dotNetNamespace = null,
        bool isTrait = false
    )
    {
        if (symbols == null)
            return null;

        Symbol symbol = new()
        {
            Name = name.Lexeme,
            Kind = kind,
            Declaration = name,
            Signature = signature,
            IsGlobal = scopes.Count == 0,
            Initializer = initializer,
            Parameters = parameters ?? [],
            Superclass = superclass,
            Traits = traits ?? [],
            IsTrait = isTrait,
            ImportPath = importPath,
            DotNetNamespace = dotNetNamespace,
            Hint = hint,
            Function = function,
        };

        CurrentSymbolScope!.Symbols.Add(symbol);
        if (scopes.Count > 0)
            scopes[^1].Symbols[name.Lexeme] = symbol;

        symbols.AddReference(name, symbol);
        return symbol;
    }

    private Symbol RecordMethod(Symbol classSymbol, FunctionStmt method, bool required = false)
    {
        Symbol symbol = new()
        {
            Name = method.Name.Lexeme,
            Kind = SymbolKind.Method,
            Declaration = method.Name,
            IsRequired = required,
            Signature =
                (required ? "required " : "")
                + (method.IsStatic ? "static " : "")
                + (
                    method.IsGetter ? $"getter {classSymbol.Name}.{method.Name.Lexeme}"
                    : method.IsSetter
                        ? $"setter {classSymbol.Name}.{method.Name.Lexeme}{ParameterList(method)}"
                    : $"method {classSymbol.Name}.{method.Name.Lexeme}{ParameterList(method)}"
                ),
            Parameters = ParameterNames(method),
            Hint = method.ReturnHint,
            Function = method,
            Owner = classSymbol,
            IsStatic = method.IsStatic,
            IsGetter = method.IsGetter,
            IsSetter = method.IsSetter,
        };

        classSymbol.Members.Add(symbol);
        symbols!.AddReference(method.Name, symbol);
        return symbol;
    }

    /// <summary>Records 'self.name = value' as a field of the class; the first assignment declares it.</summary>
    private static void RecordField(Symbol classSymbol, SetExpr set)
    {
        Symbol? field = classSymbol.Fields.FirstOrDefault(f => f.Name == set.Name.Lexeme);
        if (field == null)
        {
            field = new Symbol
            {
                Name = set.Name.Lexeme,
                Kind = SymbolKind.Field,
                Declaration = set.Name,
                Signature = $"field {classSymbol.Name}.{set.Name.Lexeme}",
                Owner = classSymbol,
            };
            classSymbol.Fields.Add(field);
        }

        field.Assignments.Add(set.Value);
    }

    /// <summary>"(a, b: number = 1): string": the parameters, and the hint for what the function returns.</summary>
    internal static string ParameterList(IFunctionNode function) =>
        "(" + string.Join(", ", ParameterNames(function)) + ")" + HintText(function.ReturnHint);

    /// <summary>
    /// Each parameter as shown in signatures: its name, ": type" when it has a hint, "= value" when
    /// it has a default, "...name" for the rest.
    /// </summary>
    internal static List<string> ParameterNames(IFunctionNode function)
    {
        List<Token> parameters = function.Parameters;
        return parameters
            .Select(
                (p, i) =>
                {
                    string name =
                        (function.HasRest && i == parameters.Count - 1 ? "..." : "")
                        + p.Lexeme
                        + HintText(function.ParameterHints.ElementAtOrDefault(i));
                    return function.Defaults.ElementAtOrDefault(i) is { } d
                        ? $"{name} = {d.Text}"
                        : name;
                }
            )
            .ToList();
    }

    /// <summary>The parameters whose hints are checked on entry: not 'any', and not a "..." parameter, which is a list.</summary>
    private static int[] HintedParameters(IFunctionNode function)
    {
        List<TypeHint?> hints = function.ParameterHints;
        int count = function.HasRest
            ? Math.Min(hints.Count, function.Parameters.Count - 1)
            : hints.Count;
        List<int> hinted = [];
        for (int i = 0; i < count; i++)
        {
            if (hints[i] is { } hint && hint.Text != "any")
                hinted.Add(i);
        }

        return hinted.Count == 0 ? [] : [.. hinted];
    }

    internal static string HintText(TypeHint? hint) => hint == null ? "" : ": " + hint.Text;

    /// <summary>A built-in type's name names no variable; a class is looked up as any name is.</summary>
    private void ResolveHint(TypeHint? hint)
    {
        if (hint == null || hint.IsNil)
            return;

        if (hint.IsUnion)
        {
            foreach (TypeHint option in hint.Options)
                ResolveHint(option);
            return;
        }

        if (!hint.IsBuiltin)
            Resolve(hint.Type);
        symbols?.AddHint(hint);
        foreach (TypeHint argument in hint.Arguments)
            ResolveHint(argument);
        foreach (TypeHint input in hint.Inputs ?? [])
            ResolveHint(input);
        ResolveHint(hint.Result);
    }

    /// <returns>The number of slots the scope used.</returns>
    private int EndScope()
    {
        Scope scope = scopes[^1];
        scopes.RemoveAt(scopes.Count - 1);

        endedScopeNames = new string[scope.SlotCount];
        foreach ((string name, (int slot, _)) in scope.Names)
            endedScopeNames[slot] = name;

        return scope.SlotCount;
    }

    /// <returns>The slot allocated for the name, or -1 at global scope.</returns>
    private int Declare(Token name)
    {
        if (scopes.Count == 0)
        {
            // A global may be declared again, but not a constant.
            if (globalConstants.Contains(name.Lexeme))
                Error(name, $"'{name.Lexeme}' is a constant, so it can't be declared again.");
            if (declaringConst)
                globalConstants.Add(name.Lexeme);
            return -1;
        }

        Scope scope = scopes[^1];

        if (scope.Names.ContainsKey(name.Lexeme))
            Error(name, "A variable with this name already exists in this scope.");
        if (declaringConst)
            scope.Constants.Add(name.Lexeme);

        int slot = scope.SlotCount++;
        scope.Names[name.Lexeme] = (slot, false);
        return slot;
    }

    private void DeclareDefined(string name)
    {
        Scope scope = scopes[^1];
        scope.Names[name] = (scope.SlotCount++, true);
    }

    private void Define(Token name)
    {
        if (scopes.Count == 0)
            return;

        Scope scope = scopes[^1];
        scope.Names[name.Lexeme] = (scope.Names[name.Lexeme].Slot, true);
    }

    /// <summary>The warning for a map key named like a Map member, which '.' can't read.</summary>
    internal static string MethodNamedKeyMessage(string key) =>
        $"The key \"{key}\" is named like a Map member, so m.{key} is the member: read the key with m[\"{key}\"].";

    private void Error(Token token, string message)
    {
        reporter.Report(
            new Diagnostic(
                DiagnosticKind.Semantic,
                token.Line,
                token.Column,
                token.Lexeme.Length,
                message,
                $" at '{token.Lexeme}'"
            )
        );
    }
}
