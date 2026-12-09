using Lox.Ast;
using Lox.Parser;

namespace Lox.Runtime;

/// <summary>
/// Tree-walking interpreter. Statements return a <see cref="Completion"/> instead of
/// throwing for break / continue / return; local variables are read from the array
/// slots the <see cref="Resolver"/> assigned; globals are looked up by name once and
/// then cached on the AST node.
/// </summary>
public sealed class Interpreter : IExprVisitor<LoxObject>, IStmtVisitor<Interpreter.Completion>
{
    public enum Completion
    {
        Normal,
        Break,
        Continue,
        Return
    }

    /// <summary>Maximum Lox call depth before a "Stack overflow." runtime error.</summary>
    public const int MaxCallDepth = 10_000;

    private readonly Globals globals = new();
    private Environment? environment;
    private LoxObject returnValue = LoxObject.Nil;
    private int callDepth;
    private TextWriter output = TextWriter.Null;
    private CancellationToken cancellation;

    public Interpreter()
    {
        DefineNatives();
    }

    public Globals Globals => globals;

    /// <summary>Where input() reads lines from.</summary>
    public TextReader Input { get; set; } = TextReader.Null;

    /// <summary>The folder relative file paths start from; null for the current directory.</summary>
    public string? BaseDirectory { get; set; }

    /// <summary>The source of Random's numbers; Random.seed replaces it.</summary>
    public Random Random { get; set; } = new();

    public string ResolvePath(string path) =>
        BaseDirectory == null ? Path.GetFullPath(path) : Path.GetFullPath(path, BaseDirectory);

    /// <summary>For input(): shows the prompt and reads a line; nil at the end of input.</summary>
    public LoxObject ReadLine(string? prompt)
    {
        if (prompt != null)
            output.Write(prompt);

        output.Flush();
        string? line = Input.ReadLine();
        CheckCancelled();
        return line == null ? LoxObject.Nil : new LoxObject(line);
    }

    public void Reset()
    {
        globals.Clear();
        environment = null;
        DefineNatives();
    }

    private void DefineNatives()
    {
        foreach (Builtin builtin in Builtins.All)
            globals.Define(builtin.Name, builtin.Value);
    }

    /// <summary>Runs resolved statements. Throws <see cref="RuntimeError"/> on failure.</summary>
    public void Interpret(List<Stmt> statements, TextWriter output, CancellationToken cancellationToken = default)
    {
        this.output = output;
        cancellation = cancellationToken;
        environment = null;
        callDepth = 0;

        try
        {
            foreach (Stmt stmt in statements)
                Execute(stmt);
        }
        finally
        {
            environment = null;
            returnValue = LoxObject.Nil;
        }
    }

    private Completion Execute(Stmt stmt) => stmt.Accept(this);

    private LoxObject Evaluate(Expr expr) => expr.Accept(this);

    private void CheckCancelled()
    {
        if (cancellation.IsCancellationRequested)
            throw new RuntimeError("Execution cancelled.");
    }

    // ---- Statements ----

    public Completion VisitExpression(ExpressionStmt expression)
    {
        Evaluate(expression.Expr);
        return Completion.Normal;
    }

    public Completion VisitPrint(PrintStmt print)
    {
        output.WriteLine(Evaluate(print.Expression).ToString());
        return Completion.Normal;
    }

    public Completion VisitVar(VarStmt var)
    {
        LoxObject value = var.Initializer == null ? LoxObject.Nil : Evaluate(var.Initializer);
        DefineVariable(var.Slot, var.Name, value);
        return Completion.Normal;
    }

    public Completion VisitFunction(FunctionStmt function)
    {
        DefineVariable(function.Slot, function.Name, new LoxObject(new LoxFunction(function, environment, false)));
        return Completion.Normal;
    }

    public Completion VisitClass(ClassStmt @class)
    {
        LoxClass? superclass = null;
        if (@class.Superclass != null)
        {
            superclass = Evaluate(@class.Superclass).AsClass()
                ?? throw new RuntimeError(@class.Superclass.Name, "Superclass must be a class.");
        }

        Environment? methodClosure = environment;
        if (superclass != null)
        {
            // One-slot scope holding 'base', matching the Resolver.
            methodClosure = new Environment(environment, 1);
            methodClosure.Values[0] = new LoxObject(superclass);
        }

        Dictionary<string, LoxFunction> methods = new();
        foreach (FunctionStmt method in @class.Methods)
            methods[method.Name.Lexeme] = new LoxFunction(method, methodClosure, method.Name.Lexeme == "init");

        DefineVariable(@class.Slot, @class.Name, new LoxObject(new LoxClass(@class.Name.Lexeme, superclass, methods)));
        return Completion.Normal;
    }

    private void DefineVariable(int slot, Token name, LoxObject value)
    {
        if (slot >= 0)
            environment!.Values[slot] = value;
        else
            globals.Define(name.Lexeme, value);
    }

    public Completion VisitBlock(BlockStmt block) =>
        ExecuteBlock(block.Statements, new Environment(environment, block.SlotCount));

    public Completion ExecuteBlock(List<Stmt> statements, Environment env)
    {
        Environment? previous = environment;
        environment = env;
        try
        {
            foreach (Stmt stmt in statements)
            {
                Completion completion = Execute(stmt);
                if (completion != Completion.Normal)
                    return completion;
            }

            return Completion.Normal;
        }
        finally
        {
            environment = previous;
        }
    }

    /// <summary>Runs a function body in its environment and returns the function's result.</summary>
    public LoxObject ExecuteFunctionBody(List<Stmt> body, Environment env)
    {
        if (ExecuteBlock(body, env) != Completion.Return)
            return LoxObject.Nil;

        LoxObject value = returnValue;
        returnValue = LoxObject.Nil;
        return value;
    }

    public Completion VisitIfStmt(IfStmt ifStatement)
    {
        if (Evaluate(ifStatement.Condition).IsTruthy())
            return Execute(ifStatement.ThenBranch);

        if (ifStatement.ElseBranch != null)
            return Execute(ifStatement.ElseBranch);

        return Completion.Normal;
    }

    public Completion VisitWhile(WhileStmt whileStatement)
    {
        while (true)
        {
            CheckCancelled();
            if (!Evaluate(whileStatement.Condition).IsTruthy())
                return Completion.Normal;

            Completion completion = Execute(whileStatement.Body);
            if (completion == Completion.Break)
                return Completion.Normal;
            if (completion == Completion.Return)
                return completion;
        }
    }

    public Completion VisitFor(ForStatement forStatement)
    {
        Environment? previous = environment;
        environment = new Environment(environment, forStatement.SlotCount);
        try
        {
            if (forStatement.Initializer != null)
                Execute(forStatement.Initializer);

            while (true)
            {
                CheckCancelled();
                if (forStatement.Condition != null && !Evaluate(forStatement.Condition).IsTruthy())
                    return Completion.Normal;

                Completion completion = Execute(forStatement.Body);
                if (completion == Completion.Break)
                    return Completion.Normal;
                if (completion == Completion.Return)
                    return completion;

                if (forStatement.Increment != null)
                    Execute(forStatement.Increment);
            }
        }
        finally
        {
            environment = previous;
        }
    }

    public Completion VisitReturn(ReturnStmt returnStatement)
    {
        returnValue = returnStatement.Value == null ? LoxObject.Nil : Evaluate(returnStatement.Value);
        return Completion.Return;
    }

    public Completion VisitBreak(BreakStmt breakStmt) => Completion.Break;

    public Completion VisitContinue(ContinueStmt continueStmt) => Completion.Continue;

    // ---- Expressions ----

    public LoxObject VisitLiteral(LiteralExpr literal) => literal.Value;

    public LoxObject VisitGrouping(GroupingExpr grouping) => Evaluate(grouping.Expression);

    public LoxObject VisitVariable(VariableExpr variable) => Read(variable, variable.Name);

    public LoxObject VisitThis(ThisExpr thisExpr) => Read(thisExpr, thisExpr.Keyword);

    public LoxObject VisitAssignment(AssignmentExpr assignment)
    {
        LoxObject value = Evaluate(assignment.Value);
        Write(assignment, assignment.Name, value);
        return value;
    }

    private LoxObject Read(VariableReference reference, Token name)
    {
        if (reference.Depth >= 0)
            return environment!.Ancestor(reference.Depth).Values[reference.Slot] ?? LoxObject.Nil;

        return GlobalCell(reference, name).Value;
    }

    private void Write(VariableReference reference, Token name, LoxObject value)
    {
        if (reference.Depth >= 0)
            environment!.Ancestor(reference.Depth).Values[reference.Slot] = value;
        else
            GlobalCell(reference, name).Value = value;
    }

    private GlobalCell GlobalCell(VariableReference reference, Token name) =>
        reference.GlobalCell ??= globals.Find(name.Lexeme)
            ?? throw new RuntimeError(name, $"Undefined variable '{name.Lexeme}'.");

    public LoxObject VisitBinary(BinaryExpr binary)
    {
        LoxObject left = Evaluate(binary.Left);
        LoxObject right = Evaluate(binary.Right);
        TokenType op = binary.Operator.Type;

        // Fast path: arithmetic and comparison on two numbers.
        if (left.IsNumber && right.IsNumber)
        {
            double a = left.GetNumber(), b = right.GetNumber();
            switch (op)
            {
                case TokenType.PLUS: return new LoxObject(a + b);
                case TokenType.MINUS: return new LoxObject(a - b);
                case TokenType.STAR: return new LoxObject(a * b);
                case TokenType.SLASH: return new LoxObject(a / b);
                case TokenType.PERCENT: return new LoxObject(a % b);
                case TokenType.GREATER: return LoxObject.FromBool(a > b);
                case TokenType.GREATER_EQUAL: return LoxObject.FromBool(a >= b);
                case TokenType.LESS: return LoxObject.FromBool(a < b);
                case TokenType.LESS_EQUAL: return LoxObject.FromBool(a <= b);
            }
        }

        try
        {
            return op switch
            {
                TokenType.PLUS => left + right,
                TokenType.MINUS => left - right,
                TokenType.STAR => left * right,
                TokenType.SLASH => left / right,
                TokenType.PERCENT => left.Modulus(right),
                TokenType.HAT => left.Power(right),
                TokenType.GREATER => LoxObject.FromBool(left > right),
                TokenType.GREATER_EQUAL => LoxObject.FromBool(left >= right),
                TokenType.LESS => LoxObject.FromBool(left < right),
                TokenType.LESS_EQUAL => LoxObject.FromBool(left <= right),
                TokenType.EQUAL_EQUAL => LoxObject.FromBool(left == right),
                TokenType.BANG_EQUAL => LoxObject.FromBool(left != right),
                _ => throw new RuntimeError($"Unknown binary operator '{binary.Operator.Lexeme}'.")
            };
        }
        catch (RuntimeError error) when (error.Token == null)
        {
            throw error.WithToken(binary.Operator);
        }
    }

    public LoxObject VisitLogical(LogicalExpr logical)
    {
        LoxObject left = Evaluate(logical.Left);
        if (logical.Operator.Type == TokenType.OR ? left.IsTruthy() : !left.IsTruthy())
            return left;

        return Evaluate(logical.Right);
    }

    public LoxObject VisitUnary(UnaryExpr unary)
    {
        if (unary.Right is IndexExpr item)
            return IncrementItem(unary, item);

        LoxObject right = Evaluate(unary.Right);

        try
        {
            switch (unary.Operator.Type)
            {
                case TokenType.MINUS:
                    return -right;
                case TokenType.BANG:
                    return !right;
                case TokenType.PLUS_PLUS:
                case TokenType.MINUS_MINUS:
                {
                    // Values are shared, so ++/-- compute a new value and store it.
                    // (C#'s ++/-- also reassign the local, so keep the old value separately.)
                    LoxObject old = right;
                    LoxObject updated = unary.Operator.Type == TokenType.PLUS_PLUS ? ++right : --right;
                    VariableExpr variable = (VariableExpr)unary.Right;
                    Write(variable, variable.Name, updated);
                    return unary.IsPostfix ? old : updated;
                }
                default:
                    throw new RuntimeError($"Unknown unary operator '{unary.Operator.Lexeme}'.");
            }
        }
        catch (RuntimeError error) when (error.Token == null)
        {
            throw error.WithToken(unary.Operator);
        }
    }

    /// <summary>list[i]++ and friends: the target and index are evaluated once.</summary>
    private LoxObject IncrementItem(UnaryExpr unary, IndexExpr item)
    {
        LoxObject target = Evaluate(item.Object);
        LoxObject index = Evaluate(item.Index);

        LoxObject old = ReadItem(target, index, item.Bracket);
        try
        {
            LoxObject updated = old;
            updated = unary.Operator.Type == TokenType.PLUS_PLUS ? ++updated : --updated;
            WriteItem(target, index, updated, item.Bracket);
            return unary.IsPostfix ? old : updated;
        }
        catch (RuntimeError error) when (error.Token == null)
        {
            throw error.WithToken(unary.Operator);
        }
    }

    public LoxObject VisitIndex(IndexExpr indexExpr)
    {
        LoxObject target = Evaluate(indexExpr.Object);
        return ReadItem(target, Evaluate(indexExpr.Index), indexExpr.Bracket);
    }

    public LoxObject VisitIndexSet(IndexSetExpr indexSet)
    {
        LoxObject target = Evaluate(indexSet.Object);
        LoxObject index = Evaluate(indexSet.Index);
        LoxObject value = Evaluate(indexSet.Value);

        WriteItem(target, index, value, indexSet.Bracket);
        return value;
    }

    private const string NotIndexable = "Only lists, maps and strings can be indexed.";

    private static LoxObject ReadItem(LoxObject target, LoxObject index, Token bracket)
    {
        try
        {
            return target.LoxType switch
            {
                LoxType.List => target.GetList().At(index),
                LoxType.Map => target.GetMap().Get(index),
                LoxType.Str => Library.CharAt(target.GetString(), index),
                _ => throw new RuntimeError(bracket, NotIndexable)
            };
        }
        catch (RuntimeError error) when (error.Token == null)
        {
            throw error.WithToken(bracket);
        }
    }

    private static void WriteItem(LoxObject target, LoxObject index, LoxObject value, Token bracket)
    {
        try
        {
            switch (target.LoxType)
            {
                case LoxType.List:
                    target.GetList().Set(index, value);
                    break;
                case LoxType.Map:
                    target.GetMap().Set(index, value);
                    break;
                case LoxType.Str:
                    throw new RuntimeError(bracket, "Strings can't be changed; build a new string instead.");
                default:
                    throw new RuntimeError(bracket, NotIndexable);
            }
        }
        catch (RuntimeError error) when (error.Token == null)
        {
            throw error.WithToken(bracket);
        }
    }

    public LoxObject VisitCall(CallExpr call)
    {
        LoxObject callee = Evaluate(call.Callee);
        ILoxCallable function = callee.AsCallable()
            ?? throw new RuntimeError(call.Paren, "Can only call functions and classes.");

        int count = call.Arguments.Count;
        if (function.Arity != ILoxCallable.Variadic && function.Arity != count)
            throw new RuntimeError(call.Paren, $"Expected {function.Arity} arguments but got {count}.");

        LoxObject[] arguments = count == 0 ? [] : new LoxObject[count];
        for (int i = 0; i < count; i++)
            arguments[i] = Evaluate(call.Arguments[i]);

        CheckCancelled();
        if (callDepth >= MaxCallDepth)
            throw new RuntimeError(call.Paren, "Stack overflow.");

        callDepth++;
        try
        {
            return function.Call(this, arguments);
        }
        catch (RuntimeError error) when (error.Token == null)
        {
            throw error.WithToken(call.Paren);
        }
        finally
        {
            callDepth--;
        }
    }

    public LoxObject VisitLambda(LambdaExpression lambda) => new(new LambdaFunction(lambda, environment));

    public LoxObject VisitGet(GetExpr getExpr)
    {
        LoxObject obj = Evaluate(getExpr.Object);

        return obj.LoxType switch
        {
            LoxType.Instance => obj.GetLoxInstance().Get(getExpr.Name),
            LoxType.NativeInstance => obj.GetNativeInstance().Get(getExpr.Name),
            LoxType.List => Library.List.Get(obj, getExpr.Name),
            LoxType.Str => Library.String.Get(obj, getExpr.Name),
            LoxType.Set => Library.Set.Get(obj, getExpr.Name),
            LoxType.Map => Library.Map.Get(obj, getExpr.Name),
            LoxType.Module => obj.AsModule()!.Get(getExpr.Name),
            _ => throw new RuntimeError(getExpr.Name, "Only instances have properties.")
        };
    }

    public LoxObject VisitSet(SetExpr setExpr)
    {
        LoxInstance instance = Evaluate(setExpr.Object).AsLoxInstance()
            ?? throw new RuntimeError(setExpr.Name, "Only instances have fields.");

        LoxObject value = Evaluate(setExpr.Value);
        instance.Set(setExpr.Name, value);
        return value;
    }

    public LoxObject VisitSuper(SuperExpr superExpr)
    {
        // 'base' is in the scope just outside the one holding 'self'.
        LoxClass superclass = environment!.Ancestor(superExpr.Depth).Values[superExpr.Slot]!.GetClass();
        LoxInstance instance = environment.Ancestor(superExpr.Depth - 1).Values[0]!.GetLoxInstance();

        LoxFunction method = superclass.FindMethod(superExpr.Method.Lexeme)
            ?? throw new RuntimeError(superExpr.Method, $"Undefined property '{superExpr.Method.Lexeme}'.");

        return new LoxObject(method.Bind(instance));
    }

    public LoxObject VisitError(ErrorExpr error) =>
        throw new RuntimeError(error.Token, "Can't run code with syntax errors.");

    public LoxObject VisitList(ListExpr listExpr)
    {
        List<LoxObject> items = new(listExpr.Items.Count);
        foreach (Expr expr in listExpr.Items)
            items.Add(Evaluate(expr));

        return new LoxObject(items);
    }
}
