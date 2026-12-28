using Smolt.Ast;
using Smolt.Parser;
using Completion = Smolt.Runtime.Interpreter.Completion;

namespace Smolt.Runtime;

/// <summary>
/// Turns statements and expressions into closures once, after resolving, so a run calls each
/// node's children directly, with its operator, slot and depth fixed, instead of dispatching
/// through Evaluate and Run and switching on the operator each time. A node it doesn't handle
/// keeps <c>Compiled</c> null and is visited, as before, its compiled children still used. The
/// closures use the interpreter's own helpers, so they and the visitors must stay in step.
/// </summary>
internal static class ClosureCompiler
{
    /// <summary>
    /// Whether scripts are compiled to closures: on unless the SMOLT_CLOSURES environment
    /// variable is 0, which runs every node by visiting, so the tests can check both ways agree.
    /// </summary>
    public static bool Enabled { get; } =
        System.Environment.GetEnvironmentVariable("SMOLT_CLOSURES") != "0";

    /// <summary>Compiles every node the resolver resolved that it can, setting each one's <c>Compiled</c>.</summary>
    public static void Compile(List<object> resolved)
    {
        foreach (object node in resolved)
        {
            if (node is Stmt stmt)
                Statement(stmt);
            else
                Expression((Expr)node);
        }
    }

    // Set while compiling the forms for NumberMode.Double (CompiledDoubles), in which number
    // literals are doubles: a closure fixes its literal when compiled, as asking the mode each
    // time a literal is read costs tight loops a fifth of their time.
    [ThreadStatic]
    private static bool doubles;

    /// <summary>The statement's closure for scripts that work in doubles, compiling it the first time.</summary>
    /// <remarks>Only for a statement compiled already: the doubles form compiles the same nodes.</remarks>
    internal static Func<Interpreter, Completion> ForDoubles(Stmt stmt)
    {
        bool before = doubles;
        doubles = true;
        try
        {
            return Statement(stmt);
        }
        finally
        {
            doubles = before;
        }
    }

    /// <summary>The expression's closure for scripts that work in doubles, compiling it the first time.</summary>
    internal static Func<Interpreter, SmoltObject> ForDoubles(Expr expr)
    {
        bool before = doubles;
        doubles = true;
        try
        {
            return Expression(expr);
        }
        finally
        {
            doubles = before;
        }
    }

    /// <summary>
    /// The statement's closure: its compiled form, or for one this doesn't handle (or that holds
    /// a yield, which a generator steps through) one that runs it by visiting.
    /// </summary>
    private static Func<Interpreter, Completion> Statement(Stmt stmt)
    {
        if ((doubles ? stmt.CompiledDoubles : stmt.Compiled) is { } done)
            return done;

        // CompiledDoubles may be set during a run, by several threads: benign (an atomic write of equivalent closures).
        if (!stmt.HasYield && TryStatement(stmt) is { } compiled)
            return doubles ? stmt.CompiledDoubles = compiled : stmt.Compiled = compiled;

        return i => i.Execute(stmt);
    }

    private static Func<Interpreter, SmoltObject> Expression(Expr expr)
    {
        if ((doubles ? expr.CompiledDoubles : expr.Compiled) is { } done)
            return done;

        // CompiledDoubles may be set during a run, by several threads: benign (an atomic write of equivalent closures).
        if (TryExpression(expr) is { } compiled)
            return doubles ? expr.CompiledDoubles = compiled : expr.Compiled = compiled;

        return i => i.Evaluate(expr);
    }

    private static Func<Interpreter, Completion>? TryStatement(Stmt stmt) =>
        stmt switch
        {
            ExpressionStmt s => ExpressionStatement(s),
            VarStmt { Slot: >= 0 } s => Var(s),
            BlockStmt s => Block(s),
            IfStmt s => If(s),
            WhileStmt s => While(s),
            ForStatement s => For(s),
            ReturnStmt s => Return(s),
            BreakStmt s => Break(s),
            ContinueStmt s => Continue(s),
            _ => null,
        };

    private static Func<Interpreter, Completion> ExpressionStatement(ExpressionStmt stmt)
    {
        Func<Interpreter, SmoltObject> value = Expression(stmt.Expr);
        return i =>
        {
            // The REPL shows a top-level expression's value: leave that to the visitor.
            if (i.showing == stmt)
                return stmt.Run(i);
            value(i);
            return Completion.Normal;
        };
    }

    private static Func<Interpreter, Completion> Var(VarStmt stmt)
    {
        int slot = stmt.Slot;
        if (stmt.Initializer == null)
            return i =>
            {
                i.environment!.Values[slot] = SmoltObject.Nil;
                return Completion.Normal;
            };

        Func<Interpreter, SmoltObject> value = Expression(stmt.Initializer);
        return i =>
        {
            i.environment!.Values[slot] = value(i);
            return Completion.Normal;
        };
    }

    private static Func<Interpreter, Completion> Block(BlockStmt block)
    {
        Func<Interpreter, Completion>[] statements = block.Statements.Select(Statement).ToArray();
        int slots = block.SlotCount;
        string[] names = block.SlotNames;
        return i =>
        {
            Environment? previous = i.environment;
            i.environment = Environment.Scope(previous, slots, names);
            try
            {
                foreach (Func<Interpreter, Completion> statement in statements)
                {
                    Completion completion = statement(i);
                    if (completion != Completion.Normal)
                        return completion;
                }

                return Completion.Normal;
            }
            finally
            {
                i.environment = previous;
            }
        };
    }

    private static Func<Interpreter, Completion> If(IfStmt stmt)
    {
        Func<Interpreter, SmoltObject> condition = Expression(stmt.Condition);
        Func<Interpreter, Completion> then = Statement(stmt.ThenBranch);
        if (stmt.ElseBranch == null)
            return i => condition(i).IsTruthy() ? then(i) : Completion.Normal;

        Func<Interpreter, Completion> otherwise = Statement(stmt.ElseBranch);
        return i => condition(i).IsTruthy() ? then(i) : otherwise(i);
    }

    private static Func<Interpreter, Completion> While(WhileStmt stmt)
    {
        Func<Interpreter, SmoltObject> condition = Expression(stmt.Condition);
        Func<Interpreter, Completion> body = Statement(stmt.Body);
        Token keyword = stmt.Keyword;
        return i =>
        {
            while (true)
            {
                i.CheckCancelled(keyword);
                if (!condition(i).IsTruthy())
                    return Completion.Normal;

                Completion completion = body(i);
                if (
                    completion != Completion.Normal
                    && i.LoopExit(completion, stmt.Label) is { } exit
                )
                    return exit;
            }
        };
    }

    private static Func<Interpreter, Completion> For(ForStatement stmt)
    {
        Func<Interpreter, Completion>? initializer =
            stmt.Initializer == null ? null : Statement(stmt.Initializer);
        Func<Interpreter, SmoltObject>? condition =
            stmt.Condition == null ? null : Expression(stmt.Condition);
        Func<Interpreter, Completion>? increment =
            stmt.Increment == null ? null : Statement(stmt.Increment);
        Func<Interpreter, Completion> body = Statement(stmt.Body);
        int slots = stmt.SlotCount;
        string[] names = stmt.SlotNames;
        Token keyword = stmt.Keyword;
        return i =>
        {
            Environment? previous = i.environment;
            i.environment = Environment.Scope(previous, slots, names);
            try
            {
                initializer?.Invoke(i);
                while (true)
                {
                    i.CheckCancelled(keyword);
                    if (condition != null && !condition(i).IsTruthy())
                        return Completion.Normal;

                    Completion completion = body(i);
                    if (
                        completion != Completion.Normal
                        && i.LoopExit(completion, stmt.Label) is { } exit
                    )
                        return exit;

                    increment?.Invoke(i);
                }
            }
            finally
            {
                i.environment = previous;
            }
        };
    }

    private static Func<Interpreter, Completion> Return(ReturnStmt stmt)
    {
        if (stmt.Value == null)
            return i =>
            {
                i.returnValue = SmoltObject.Nil;
                return Completion.Return;
            };

        Func<Interpreter, SmoltObject> value = Expression(stmt.Value);
        if (stmt.Check != null)
            return i =>
            {
                i.returnValue = value(i);
                if (i.CheckHints)
                    HintChecks.CheckReturn(i, stmt, i.returnValue);
                return Completion.Return;
            };

        return i =>
        {
            i.returnValue = value(i);
            return Completion.Return;
        };
    }

    private static Func<Interpreter, Completion> Break(BreakStmt stmt)
    {
        string? label = stmt.Label?.Lexeme;
        return i =>
        {
            i.pendingLabel = label;
            return Completion.Break;
        };
    }

    private static Func<Interpreter, Completion> Continue(ContinueStmt stmt)
    {
        string? label = stmt.Label?.Lexeme;
        return i =>
        {
            i.pendingLabel = label;
            return Completion.Continue;
        };
    }

    // ---- Expressions ----

    private static Func<Interpreter, SmoltObject>? TryExpression(Expr expr) =>
        expr switch
        {
            LiteralExpr e => Literal(e.Value),
            GroupingExpr e => Expression(e.Expression),
            VariableExpr e => Variable(e, e.Name),
            AssignmentExpr e => Assignment(e),
            BinaryExpr { BuiltinType: null } e => Binary(e),
            LogicalExpr e => Logical(e),
            UnaryExpr e => Unary(e),
            CompoundAssignExpr { Target: VariableExpr } e => Compound(e),
            CallExpr { HasSpread: false, Names: null } e => Call(e),
            ThisExpr e => Variable(e, e.Keyword),
            GetExpr e => Get(e),
            SetExpr e => Set(e),
            IndexExpr e => Index(e),
            IndexSetExpr e => IndexSet(e),
            ConditionalExpr e => Conditional(e),
            ListExpr e when !e.Items.Exists(x => x is SpreadExpr or ForElement or IfElement) =>
                List(e),
            _ => null,
        };

    /// <summary>A literal: in the doubles form, an exact number is its double.</summary>
    private static Func<Interpreter, SmoltObject> Literal(SmoltObject value)
    {
        SmoltObject literal = doubles ? value.AsDoubleForm() : value;
        return _ => literal;
    }

    private static Func<Interpreter, SmoltObject> Variable(VariableReference reference, Token name)
    {
        int slot = reference.Slot;
        return reference.Depth switch
        {
            0 => i => i.environment!.Values[slot],
            1 => i => i.environment!.Enclosing!.Values[slot],
            2 => i => i.environment!.Enclosing!.Enclosing!.Values[slot],
            > 2 => i => i.environment!.Ancestor(reference.Depth).Values[slot],
            _ => i => i.Read(reference, name),
        };
    }

    /// <summary>Stores a value in a variable, as <see cref="Interpreter.Write"/> does.</summary>
    private static Action<Interpreter, SmoltObject> Store(VariableReference reference, Token name)
    {
        int slot = reference.Slot;
        return reference.Depth switch
        {
            0 => (i, v) => i.environment!.Values[slot] = v,
            1 => (i, v) => i.environment!.Enclosing!.Values[slot] = v,
            > 1 => (i, v) => i.environment!.Ancestor(reference.Depth).Values[slot] = v,
            _ => (i, v) => i.Write(reference, name, v),
        };
    }

    private static Func<Interpreter, SmoltObject> Assignment(AssignmentExpr expr)
    {
        Func<Interpreter, SmoltObject> value = Expression(expr.Value);
        Action<Interpreter, SmoltObject> store = Store(expr, expr.Name);
        return i =>
        {
            SmoltObject v = value(i);
            store(i, v);
            return v;
        };
    }

    private static Func<Interpreter, SmoltObject> Binary(BinaryExpr expr)
    {
        Func<Interpreter, SmoltObject> left = Expression(expr.Left);
        Func<Interpreter, SmoltObject> right = Expression(expr.Right);
        Token op = expr.Operator;
        return op.Type switch
        {
            TokenType.PLUS => i =>
            {
                SmoltObject l = left(i);
                SmoltObject r = right(i);
                return l.IsNumber && r.IsNumber ? SmoltObject.Add(l, r) : i.Apply(op, l, r);
            },
            TokenType.MINUS => i =>
            {
                SmoltObject l = left(i);
                SmoltObject r = right(i);
                return l.IsNumber && r.IsNumber ? SmoltObject.Subtract(l, r) : i.Apply(op, l, r);
            },
            TokenType.STAR => i =>
            {
                SmoltObject l = left(i);
                SmoltObject r = right(i);
                return l.IsNumber && r.IsNumber ? SmoltObject.Multiply(l, r) : i.Apply(op, l, r);
            },
            TokenType.LESS => i =>
            {
                SmoltObject l = left(i);
                SmoltObject r = right(i);
                return l.IsNumber && r.IsNumber
                    ? SmoltObject.FromBool(SmoltObject.Order(l, r) < 0)
                    : i.Apply(op, l, r);
            },
            TokenType.LESS_EQUAL => i =>
            {
                SmoltObject l = left(i);
                SmoltObject r = right(i);
                return l.IsNumber && r.IsNumber
                    ? SmoltObject.FromBool(SmoltObject.Order(l, r) <= 0)
                    : i.Apply(op, l, r);
            },
            TokenType.GREATER => i =>
            {
                SmoltObject l = left(i);
                SmoltObject r = right(i);
                return l.IsNumber && r.IsNumber
                    ? SmoltObject.FromBool(SmoltObject.Order(l, r) > 0)
                    : i.Apply(op, l, r);
            },
            TokenType.GREATER_EQUAL => i =>
            {
                SmoltObject l = left(i);
                SmoltObject r = right(i);
                return l.IsNumber && r.IsNumber
                    ? SmoltObject.FromBool(SmoltObject.Order(l, r) >= 0)
                    : i.Apply(op, l, r);
            },
            _ => i => i.Apply(op, left(i), right(i)),
        };
    }

    private static Func<Interpreter, SmoltObject> Logical(LogicalExpr expr)
    {
        Func<Interpreter, SmoltObject> left = Expression(expr.Left);
        Func<Interpreter, SmoltObject> right = Expression(expr.Right);
        return expr.Operator.Type switch
        {
            TokenType.OR => i => left(i) is var l && l.IsTruthy() ? l : right(i),
            TokenType.QUESTION_QUESTION => i => left(i) is var l && !l.IsNil ? l : right(i),
            _ => i => left(i) is var l && !l.IsTruthy() ? l : right(i),
        };
    }

    private static Func<Interpreter, SmoltObject>? Unary(UnaryExpr expr)
    {
        Token op = expr.Operator;
        if (op.Type is TokenType.PLUS_PLUS or TokenType.MINUS_MINUS)
        {
            if (expr.Right is not VariableExpr variable)
                return null;

            Func<Interpreter, SmoltObject> read = Variable(variable, variable.Name);
            Action<Interpreter, SmoltObject> store = Store(variable, variable.Name);
            bool up = op.Type == TokenType.PLUS_PLUS;
            bool postfix = expr.IsPostfix;
            return i =>
            {
                SmoltObject old = read(i);
                SmoltObject updated = old;
                try
                {
                    updated = up ? ++updated : --updated;
                }
                catch (RuntimeError error) when (error.Token == null)
                {
                    throw error.WithToken(op);
                }

                store(i, updated);
                return postfix ? old : updated;
            };
        }

        if (op.Type is not (TokenType.MINUS or TokenType.BANG))
            return null;

        Func<Interpreter, SmoltObject> right = Expression(expr.Right);
        bool negate = op.Type == TokenType.MINUS;
        return i =>
        {
            SmoltObject value = right(i);
            try
            {
                return negate ? -value : !value;
            }
            catch (RuntimeError error) when (error.Token == null)
            {
                throw error.WithToken(op);
            }
        };
    }

    private static Func<Interpreter, SmoltObject>? Compound(CompoundAssignExpr expr)
    {
        Token op = expr.Operator;
        if (op.Type == TokenType.QUESTION_QUESTION)
            return null;

        VariableExpr variable = (VariableExpr)expr.Target;
        Func<Interpreter, SmoltObject> read = Variable(variable, variable.Name);
        Action<Interpreter, SmoltObject> store = Store(variable, variable.Name);
        Func<Interpreter, SmoltObject> value = Expression(expr.Value);
        return i =>
        {
            SmoltObject updated = i.Apply(op, read(i), value(i));
            store(i, updated);
            return updated;
        };
    }

    private static Func<Interpreter, SmoltObject> Call(CallExpr call)
    {
        Func<Interpreter, SmoltObject>[] arguments = call.Arguments.Select(Expression).ToArray();
        int count = arguments.Length;
        Token paren = call.Paren;

        if (call.Callee is GetExpr { Optional: false } get)
        {
            Func<Interpreter, SmoltObject> receiver = Expression(get.Object);
            string name = get.Name.Lexeme;
            bool isPrivate = Interpreter.IsPrivateName(name);
            return i =>
            {
                SmoltObject obj = receiver(i);
                if (
                    !isPrivate
                    && obj.AsSmoltInstance() is { } instance
                    && instance.PlainMethod(name) is { } method
                    && method.ScopeFor(obj) is { } scope
                )
                {
                    Interpreter.CheckArity(method, call);
                    for (int k = 0; k < count; k++)
                        scope.Values[k] = arguments[k](i);
                    return i.Invoke(method, paren, scope, count);
                }

                return i.CallMember(obj, get, call);
            };
        }

        Func<Interpreter, SmoltObject> callee = Expression(call.Callee);
        return i =>
        {
            SmoltObject value = callee(i);
            if (
                value.AsCallable() is IScriptCallable script
                && count <= script.Arity
                && count >= script.MinArity
                && script.NewScope() is { } scope
            )
            {
                for (int k = 0; k < count; k++)
                    scope.Values[k] = arguments[k](i);
                return i.Invoke(script, paren, scope, count);
            }

            return i.CallValue(value, call, null);
        };
    }

    private static Func<Interpreter, SmoltObject> Get(GetExpr get)
    {
        Func<Interpreter, SmoltObject> receiver = Expression(get.Object);
        Token name = get.Name;
        bool optional = get.Optional;
        ClassStmt? inside = get.InsideClass;
        return i =>
        {
            SmoltObject obj = receiver(i);
            if (Interpreter.IsSkipped(obj) || optional && obj.IsNil)
                return Interpreter.Skipped;

            Interpreter.CheckPrivate(obj, name, inside);
            return i.GetMember(obj, name);
        };
    }

    private static Func<Interpreter, SmoltObject> Set(SetExpr set)
    {
        Func<Interpreter, SmoltObject> receiver = Expression(set.Object);
        Func<Interpreter, SmoltObject> value = Expression(set.Value);
        Token name = set.Name;
        ClassStmt? inside = set.InsideClass;
        return i =>
        {
            SmoltObject target = Interpreter.Fields(receiver(i), name);
            Interpreter.CheckPrivate(target, name, inside);
            SmoltObject v = value(i);
            i.SetMember(target, name, v);
            return v;
        };
    }

    private static Func<Interpreter, SmoltObject> Index(IndexExpr index)
    {
        Func<Interpreter, SmoltObject> receiver = Expression(index.Object);
        Func<Interpreter, SmoltObject> key = Expression(index.Index);
        Token bracket = index.Bracket;
        bool optional = index.Optional;
        return i =>
        {
            SmoltObject target = receiver(i);
            if (Interpreter.IsSkipped(target) || optional && target.IsNil)
                return Interpreter.Skipped;

            return Interpreter.ReadItem(target, key(i), bracket);
        };
    }

    private static Func<Interpreter, SmoltObject> IndexSet(IndexSetExpr set)
    {
        Func<Interpreter, SmoltObject> receiver = Expression(set.Object);
        Func<Interpreter, SmoltObject> key = Expression(set.Index);
        Func<Interpreter, SmoltObject> value = Expression(set.Value);
        Token bracket = set.Bracket;
        return i =>
        {
            SmoltObject target = receiver(i);
            SmoltObject index = key(i);
            SmoltObject v = value(i);
            Interpreter.WriteItem(target, index, v, bracket);
            return v;
        };
    }

    private static Func<Interpreter, SmoltObject> Conditional(ConditionalExpr expr)
    {
        Func<Interpreter, SmoltObject> condition = Expression(expr.Condition);
        Func<Interpreter, SmoltObject> then = Expression(expr.ThenValue);
        Func<Interpreter, SmoltObject> otherwise = Expression(expr.ElseValue);
        return i => condition(i).IsTruthy() ? then(i) : otherwise(i);
    }

    private static Func<Interpreter, SmoltObject> List(ListExpr list)
    {
        Func<Interpreter, SmoltObject>[] items = list.Items.Select(Expression).ToArray();
        return i =>
        {
            List<SmoltObject> values = new(items.Length);
            foreach (Func<Interpreter, SmoltObject> item in items)
                values.Add(item(i));
            return new SmoltObject(values);
        };
    }
}
