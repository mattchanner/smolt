using Lox.Ast;
using Lox.Parser;
using LoxEditor.ViewModels;

namespace LoxEditor.Editor;

/// <summary>
/// Builds the Structure panel's tree from the AST. This is one of the three AST
/// visitors (with the Interpreter and Resolver): a new AST node needs a case here too.
/// </summary>
public sealed class SyntaxTreeBuilder : IExprVisitor<SyntaxNode>, IStmtVisitor<SyntaxNode>
{
    public static IReadOnlyList<SyntaxNode> Build(IEnumerable<Stmt> statements)
    {
        SyntaxTreeBuilder builder = new();
        return statements.Select(s => s.Accept(builder)).ToList();
    }

    private SyntaxNode Node(string kind, string text, Token? token, params IEnumerable<SyntaxNode?> children)
    {
        List<SyntaxNode> list = children.OfType<SyntaxNode>().ToList();

        // Nodes without their own token take the position of their first child.
        int line = token?.Line ?? list.FirstOrDefault(c => c.Line > 0)?.Line ?? 0;
        int column = token?.Column ?? list.FirstOrDefault(c => c.Line > 0)?.Column ?? 0;
        return new SyntaxNode(kind, text, line, column, list);
    }

    private SyntaxNode Group(string kind, IEnumerable<Stmt> statements) =>
        Node(kind, "", null, statements.Select(s => s.Accept(this)));

    private SyntaxNode? Optional(Expr? expr) => expr?.Accept(this);

    private SyntaxNode? Optional(Stmt? stmt) => stmt?.Accept(this);

    private static string Parameters(List<Token> parameters) =>
        "(" + string.Join(", ", parameters.Select(p => p.Lexeme)) + ")";

    // ---- Statements ----

    public SyntaxNode VisitExpression(ExpressionStmt expression) => expression.Expr.Accept(this);

    public SyntaxNode VisitPrint(PrintStmt print) => Node("print", "", null, print.Expression.Accept(this));

    public SyntaxNode VisitVar(VarStmt var) => Node("let", var.Name.Lexeme, var.Name, Optional(var.Initializer));

    public SyntaxNode VisitFunction(FunctionStmt function) =>
        Node("fun", function.Name.Lexeme + Parameters(function.Parameters), function.Name,
            function.Body.Select(s => s.Accept(this)));

    public SyntaxNode VisitClass(ClassStmt @class)
    {
        string text = @class.Superclass == null
            ? @class.Name.Lexeme
            : $"{@class.Name.Lexeme} < {@class.Superclass.Name.Lexeme}";

        return Node("class", text, @class.Name, @class.Methods.Select(m => m.Accept(this)));
    }

    public SyntaxNode VisitBlock(BlockStmt block) => Group("block", block.Statements);

    public SyntaxNode VisitIfStmt(IfStmt ifStatement) =>
        Node("if", "", null,
            ifStatement.Condition.Accept(this),
            ifStatement.ThenBranch.Accept(this),
            ifStatement.ElseBranch == null ? null : Node("else", "", null, ifStatement.ElseBranch.Accept(this)));

    public SyntaxNode VisitWhile(WhileStmt whileStatement) =>
        Node("while", "", null, whileStatement.Condition.Accept(this), whileStatement.Body.Accept(this));

    public SyntaxNode VisitFor(ForStatement forStatement) =>
        Node("for", "", forStatement.Keyword,
            Optional(forStatement.Initializer),
            Optional(forStatement.Condition),
            Optional(forStatement.Increment),
            forStatement.Body.Accept(this));

    public SyntaxNode VisitReturn(ReturnStmt returnStatement) =>
        Node("return", "", returnStatement.Keyword, Optional(returnStatement.Value));

    public SyntaxNode VisitBreak(BreakStmt breakStmt) => Node("break", "", breakStmt.Keyword);

    public SyntaxNode VisitContinue(ContinueStmt continueStmt) => Node("continue", "", continueStmt.Keyword);

    // ---- Expressions ----

    public SyntaxNode VisitAssignment(AssignmentExpr assignment) =>
        Node("assign", assignment.Name.Lexeme, assignment.Name, assignment.Value.Accept(this));

    public SyntaxNode VisitBinary(BinaryExpr binary) =>
        Node("binary", binary.Operator.Lexeme, binary.Operator, binary.Left.Accept(this), binary.Right.Accept(this));

    public SyntaxNode VisitLogical(LogicalExpr logical) =>
        Node("logical", logical.Operator.Lexeme, logical.Operator, logical.Left.Accept(this), logical.Right.Accept(this));

    public SyntaxNode VisitGrouping(GroupingExpr grouping) => Node("group", "", null, grouping.Expression.Accept(this));

    public SyntaxNode VisitLiteral(LiteralExpr literal) =>
        Node("literal", literal.Value.IsStr ? $"\"{literal.Value}\"" : literal.Value.ToString(), null);

    public SyntaxNode VisitUnary(UnaryExpr unary) =>
        Node(unary.IsPostfix ? "postfix" : "unary", unary.Operator.Lexeme, unary.Operator, unary.Right.Accept(this));

    public SyntaxNode VisitVariable(VariableExpr variable) => Node("variable", variable.Name.Lexeme, variable.Name);

    public SyntaxNode VisitCall(CallExpr call) =>
        Node("call", "", call.Paren, [call.Callee.Accept(this), .. call.Arguments.Select(a => a.Accept(this))]);

    public SyntaxNode VisitLambda(LambdaExpression lambda) =>
        Node("lambda", Parameters(lambda.Parameters), lambda.Keyword, lambda.Body.Select(s => s.Accept(this)));

    public SyntaxNode VisitGet(GetExpr getExpr) => Node("get", getExpr.Name.Lexeme, getExpr.Name, getExpr.Object.Accept(this));

    public SyntaxNode VisitSet(SetExpr setExpr) =>
        Node("set", setExpr.Name.Lexeme, setExpr.Name, setExpr.Object.Accept(this), setExpr.Value.Accept(this));

    public SyntaxNode VisitIndex(IndexExpr indexExpr) =>
        Node("index", "[]", indexExpr.Bracket, indexExpr.Object.Accept(this), indexExpr.Index.Accept(this));

    public SyntaxNode VisitIndexSet(IndexSetExpr indexSet) =>
        Node("set", "[]", indexSet.Bracket, indexSet.Object.Accept(this), indexSet.Index.Accept(this), indexSet.Value.Accept(this));

    public SyntaxNode VisitThis(ThisExpr thisExpr) => Node("self", "", thisExpr.Keyword);

    public SyntaxNode VisitSuper(SuperExpr superExpr) => Node("base", superExpr.Method.Lexeme, superExpr.Keyword);

    public SyntaxNode VisitError(ErrorExpr error) => Node("error", "missing expression", error.Token);

    public SyntaxNode VisitList(ListExpr listExpr) => Node("list", "", listExpr.Token, listExpr.Items.Select(i => i.Accept(this)));
}
