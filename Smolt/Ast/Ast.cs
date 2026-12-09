using Smolt.Parser;
using Smolt.Runtime;

namespace Smolt.Ast;

// Resolution data (Depth, Slot, SlotCount) is filled in by the Resolver and
// read by the Interpreter. Depth -1 / Slot -1 means "global, look up by name".

public abstract class Stmt
{
    public abstract R Accept<R>(IStmtVisitor<R> visitor);
}

public abstract class Expr
{
    public abstract R Accept<R>(IExprVisitor<R> visitor);
}

/// <summary>A node that introduces a local scope and so needs an environment of SlotCount slots.</summary>
public interface IScopeNode
{
    int SlotCount { get; set; }

    /// <summary>The source text the scope covers, for tooling.</summary>
    SourceSpan Span { get; }
}

/// <summary>A range of source text from the start of one token to the end of another (1-based, end inclusive).</summary>
public readonly record struct SourceSpan(int StartLine, int StartColumn, int EndLine, int EndColumn)
{
    public static SourceSpan From(Token start, Token end) =>
        new(start.Line, start.Column, end.Line, end.Column + Math.Max(0, end.Lexeme.Length - 1));

    /// <summary>True if the position lies within the span (or just after its last character).</summary>
    public bool Contains(int line, int column) =>
        (line > StartLine || line == StartLine && column >= StartColumn)
        && (line < EndLine || line == EndLine && column <= EndColumn + 1);
}

/// <summary>A reference to a variable, resolved to a (Depth, Slot) pair or to a global.</summary>
public abstract class VariableReference : Expr
{
    public int Depth { get; internal set; } = -1;
    public int Slot { get; internal set; } = -1;
    public bool IsGlobal => Depth < 0;

    /// <summary>Cached global cell, set by the interpreter on first global access.</summary>
    internal GlobalCell? GlobalCell { get; set; }

    internal void Resolve(int depth, int slot)
    {
        Depth = depth;
        Slot = slot;
    }
}

public abstract class Declaration : Stmt
{
    /// <summary>The local slot the declaration defines, or -1 for a global.</summary>
    public int Slot { get; internal set; } = -1;
}

public class ExpressionStmt(Expr expr) : Stmt
{
    public Expr Expr { get; } = expr;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitExpression(this);
}

public class FunctionStmt(Token name, List<Token> parameters, List<Stmt> body) : Declaration, IScopeNode
{
    public SourceSpan Span { get; internal set; }
    public Token Name { get; } = name;
    public List<Token> Parameters { get; } = parameters;
    public List<Stmt> Body { get; } = body;
    public int SlotCount { get; set; }

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitFunction(this);
}

public class IfStmt(Expr condition, Stmt thenBranch, Stmt? elseBranch) : Stmt
{
    public Expr Condition { get; } = condition;
    public Stmt ThenBranch { get; } = thenBranch;
    public Stmt? ElseBranch { get; } = elseBranch;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitIfStmt(this);
}

/// <summary>A for loop. The initializer's variable lives in the loop's own scope.</summary>
public class ForStatement(Token keyword, Stmt? initializer, Expr? condition, Stmt? increment, Stmt body)
    : Stmt, IScopeNode
{
    public SourceSpan Span { get; internal set; }
    public Token Keyword { get; } = keyword;
    public Stmt? Initializer { get; } = initializer;
    public Expr? Condition { get; } = condition;
    public Stmt? Increment { get; } = increment;
    public Stmt Body { get; } = body;
    public int SlotCount { get; set; }

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitFor(this);
}

public class WhileStmt(Expr condition, Stmt body) : Stmt
{
    public Expr Condition { get; } = condition;
    public Stmt Body { get; } = body;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitWhile(this);
}

public class BlockStmt(List<Stmt> statements) : Stmt, IScopeNode
{
    public SourceSpan Span { get; internal set; }
    public List<Stmt> Statements { get; } = statements;
    public int SlotCount { get; set; }

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitBlock(this);
}

public class ReturnStmt(Token keyword, Expr? value) : Stmt
{
    public Token Keyword { get; } = keyword;
    public Expr? Value { get; } = value;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitReturn(this);
}

public class BreakStmt(Token keyword) : Stmt
{
    public Token Keyword { get; } = keyword;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitBreak(this);
}

public class ContinueStmt(Token keyword) : Stmt
{
    public Token Keyword { get; } = keyword;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitContinue(this);
}

public class PrintStmt(Expr expression) : Stmt
{
    public Expr Expression { get; } = expression;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitPrint(this);
}

public class VarStmt(Token name, Expr? initializer) : Declaration
{
    public Token Name { get; } = name;
    public Expr? Initializer { get; } = initializer;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitVar(this);
}

public class ClassStmt(Token name, VariableExpr? superclass, List<FunctionStmt> methods) : Declaration
{
    public SourceSpan Span { get; internal set; }
    public Token Name { get; } = name;
    public VariableExpr? Superclass { get; } = superclass;
    public List<FunctionStmt> Methods { get; } = methods;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitClass(this);
}

public class CallExpr(Expr callee, Token paren, List<Expr> arguments) : Expr
{
    public Expr Callee { get; } = callee;
    public Token Paren { get; } = paren;
    public List<Expr> Arguments { get; } = arguments;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitCall(this);
}

public class AssignmentExpr(Token name, Expr value) : VariableReference
{
    public Token Name { get; } = name;
    public Expr Value { get; } = value;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitAssignment(this);
}

public class BinaryExpr(Expr left, Token op, Expr right) : Expr
{
    public Expr Left { get; } = left;
    public Token Operator { get; } = op;
    public Expr Right { get; } = right;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitBinary(this);
}

public class LogicalExpr(Expr left, Token op, Expr right) : Expr
{
    public Expr Left { get; } = left;
    public Token Operator { get; } = op;
    public Expr Right { get; } = right;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitLogical(this);
}

public class GroupingExpr(Expr expression) : Expr
{
    public Expr Expression { get; } = expression;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitGrouping(this);
}

public class LiteralExpr(SmoltObject value) : Expr
{
    public SmoltObject Value { get; } = value;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitLiteral(this);
}

/// <summary>
/// A unary operator. For ++ and -- the operand is always a VariableExpr;
/// IsPostfix distinguishes x++ (yields the old value) from ++x (yields the new value).
/// </summary>
public class UnaryExpr(Token op, Expr right, bool isPostfix = false) : Expr
{
    public Token Operator { get; } = op;
    public Expr Right { get; } = right;
    public bool IsPostfix { get; } = isPostfix;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitUnary(this);
}

public class VariableExpr(Token name) : VariableReference
{
    public Token Name { get; } = name;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitVariable(this);
}

public class LambdaExpression(Token keyword, List<Token> parameters, List<Stmt> body) : Expr, IScopeNode
{
    public SourceSpan Span { get; internal set; }
    public Token Keyword { get; } = keyword;
    public List<Token> Parameters { get; } = parameters;
    public List<Stmt> Body { get; } = body;
    public int SlotCount { get; set; }

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitLambda(this);
}

public class GetExpr(Expr obj, Token name) : Expr
{
    public Expr Object { get; } = obj;
    public Token Name { get; } = name;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitGet(this);
}

public class SetExpr(Expr obj, Token name, Expr value) : Expr
{
    public Expr Object { get; } = obj;
    public Token Name { get; } = name;
    public Expr Value { get; } = value;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitSet(this);
}

/// <summary>list[index]. Bracket is the '[' token, used for error locations.</summary>
public class IndexExpr(Expr obj, Token bracket, Expr index) : Expr
{
    public Expr Object { get; } = obj;
    public Token Bracket { get; } = bracket;
    public Expr Index { get; } = index;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitIndex(this);
}

/// <summary>list[index] = value.</summary>
public class IndexSetExpr(Expr obj, Token bracket, Expr index, Expr value) : Expr
{
    public Expr Object { get; } = obj;
    public Token Bracket { get; } = bracket;
    public Expr Index { get; } = index;
    public Expr Value { get; } = value;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitIndexSet(this);
}

public class ThisExpr(Token keyword) : VariableReference
{
    public Token Keyword { get; } = keyword;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitThis(this);
}

public class SuperExpr(Token keyword, Token method) : VariableReference
{
    public Token Keyword { get; } = keyword;
    public Token Method { get; } = method;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitSuper(this);
}

public class ListExpr(Token token, List<Expr> items) : Expr
{
    public Token Token { get; } = token;
    public List<Expr> Items { get; } = items;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitList(this);
}

/// <summary>
/// Stands in for an expression that is missing or couldn't be parsed, so the code around it
/// can still be analysed. Only produced alongside a syntax error, so it is never run.
/// </summary>
public class ErrorExpr(Token token) : Expr
{
    /// <summary>The token where the expression was expected.</summary>
    public Token Token { get; } = token;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitError(this);
}
