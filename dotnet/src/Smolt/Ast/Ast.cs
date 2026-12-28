using Smolt.Parser;
using Smolt.Runtime;

namespace Smolt.Ast;

// Resolution data (Depth, Slot, SlotCount) is filled in by the Resolver and
// read by the Interpreter. Depth -1 / Slot -1 means "global, look up by name".

public abstract class Stmt
{
    /// <summary>Where the statement starts, for the debugger; 0 when the parser didn't set it.</summary>
    public int Line { get; internal set; }

    /// <summary>The imported file the statement is in; null for the script being run.</summary>
    public string? File { get; internal set; }

    /// <summary>
    /// Whether a yield is in this statement (or is it), not counting functions inside it: the
    /// interpreter runs such a statement step by step in a generator. Set by the Resolver.
    /// </summary>
    public bool HasYield { get; internal set; }

    public abstract R Accept<R>(IStmtVisitor<R> visitor);

    /// <summary>Runs the statement: <see cref="Accept"/> without a generic method's dispatch, which is slow.</summary>
    internal abstract Interpreter.Completion Run(Interpreter interpreter);

    /// <summary>The statement compiled to a closure (<see cref="Runtime.ClosureCompiler"/>); null to run it by visiting.</summary>
    internal Func<Interpreter, Interpreter.Completion>? Compiled;

    /// <summary>As <see cref="Compiled"/>, for scripts that work in doubles; made the first time one runs it.</summary>
    internal Func<Interpreter, Interpreter.Completion>? CompiledDoubles;
}

public abstract class Expr
{
    public abstract R Accept<R>(IExprVisitor<R> visitor);

    /// <summary>Evaluates the expression: <see cref="Accept"/> without a generic method's dispatch, which is slow.</summary>
    internal abstract SmoltObject Evaluate(Interpreter interpreter);

    /// <summary>The expression compiled to a closure (<see cref="Runtime.ClosureCompiler"/>); null to evaluate it by visiting.</summary>
    internal Func<Interpreter, SmoltObject>? Compiled;

    /// <summary>As <see cref="Compiled"/>, for scripts that work in doubles; made the first time one runs it.</summary>
    internal Func<Interpreter, SmoltObject>? CompiledDoubles;
}

/// <summary>A node that introduces a local scope and so needs an environment of SlotCount slots.</summary>
public interface IScopeNode
{
    int SlotCount { get; set; }

    /// <summary>The name in each slot, so the debugger can show local variables.</summary>
    string[] SlotNames { get; set; }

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

    /// <summary>
    /// A local's slot in its environment; for a global, the number the Resolver gave its name in
    /// this file, which indexes the interpreter's <see cref="Runtime.GlobalBinding"/> cells.
    /// </summary>
    public int Slot { get; internal set; } = -1;

    public bool IsGlobal => Depth < 0;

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

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitExpression(this);
}

/// <summary>A parameter's default value, and how it was written (for signatures in the editor).</summary>
public sealed record ParameterDefault(Expr Value, string Text);

/// <summary>
/// A type hint, as in "r: number" or "c: shapes.Circle": a built-in type's name or a class. The
/// editor completes and checks with it; at run time a parameter's hint is checked as the function
/// is entered (see Runtime.HintChecks).
/// </summary>
/// <param name="Type">The name as an expression: a variable, or a module's member for "shapes.Circle".</param>
public sealed record TypeHint(Expr Type, string Text)
{
    /// <summary>The hints that name a kind of value rather than a class.</summary>
    public static readonly IReadOnlyList<string> BuiltinNames =
    [
        "number",
        "string",
        "boolean",
        "list",
        "set",
        "map",
        "function",
        "generator",
        "any",
    ];

    public bool IsBuiltin => Type is VariableExpr && BuiltinNames.Contains(Base);

    /// <summary>The type without its "&lt;...&gt;": "list" for "list&lt;Order&gt;"; the whole text for most hints.</summary>
    public string Base => BaseText ?? Text;

    /// <summary>For "list&lt;Order&gt;": the text before the '&lt;'; null when no types are written in '&lt;&gt;'.</summary>
    public string? BaseText { get; init; }

    /// <summary>
    /// For "list&lt;Order&gt;" or "map&lt;string, number&gt;": the types of a list's, set's or
    /// generator's items, or of a map's keys then values; empty when none are written. Only the
    /// editor uses them: at run time a hint checks that the value is a list, not what is in it.
    /// </summary>
    public IReadOnlyList<TypeHint> Arguments { get; init; } = [];

    /// <summary>
    /// For "function(Order, number): string": the types it is called with; null for a plain
    /// "function" and every other hint. As with <see cref="Arguments"/>, only the editor uses
    /// these: at run time the value must be callable.
    /// </summary>
    public IReadOnlyList<TypeHint>? Inputs { get; init; }

    /// <summary>What a function hint says the function gives, after its ')'; null when it doesn't say.</summary>
    public TypeHint? Result { get; init; }

    /// <summary>How many types a built-in type takes in '&lt;&gt;': map 2; list, set and generator 1; others none.</summary>
    public static int ArgumentCount(string type) =>
        type switch
        {
            "map" => 2,
            "list" or "set" or "generator" => 1,
            _ => 0,
        };

    /// <summary>
    /// The built-in type an expression in a type's place names (`x is number`, the pattern
    /// `number n`): a bare built-in name, or "nil" for the literal; null for anything else. These
    /// names always mean the type there, as they do in a hint, whatever a variable is called.
    /// </summary>
    public static string? BuiltinTypeOf(Expr type) =>
        type switch
        {
            VariableExpr variable when BuiltinNames.Contains(variable.Name.Lexeme) => variable
                .Name
                .Lexeme,
            LiteralExpr { Value.IsNil: true } => "nil",
            _ => null,
        };

    /// <summary>
    /// For "number | string | nil": each part, a hint of its own; empty for a single type. A
    /// value fits a union when it fits any part. <see cref="Type"/> is then the first part's.
    /// </summary>
    public IReadOnlyList<TypeHint> Options { get; init; } = [];

    public bool IsUnion => Options.Count > 0;

    /// <summary>The "nil" part of a union, which says nil is expected (nil fits every hint anyway).</summary>
    public bool IsNil => Type is LiteralExpr && Text == "nil";
}

/// <summary>What a function, method or lambda declares about its parameters.</summary>
public interface IFunctionNode
{
    List<Token> Parameters { get; }
    List<ParameterDefault?> Defaults { get; }
    bool HasRest { get; }

    /// <summary>Per parameter, its type hint or null. May be shorter than the parameters.</summary>
    List<TypeHint?> ParameterHints { get; }

    /// <summary>The hint after the parameters, for what it returns.</summary>
    TypeHint? ReturnHint { get; }

    /// <summary>
    /// The positions of the parameters whose hints are checked when the function is called:
    /// hinted, other than 'any' and a "..." parameter. Set by the Resolver.
    /// </summary>
    int[] HintedParameters { get; set; }

    /// <summary>How many arguments a call must give: those before the first default, not a "..." one. Set by the Resolver.</summary>
    int RequiredCount { get; set; }

    /// <summary>Whether a yield is in the body, so a call makes a generator rather than running it. Set by the Resolver.</summary>
    bool IsGenerator { get; set; }
}

public class FunctionStmt(
    Token name,
    List<Token> parameters,
    List<Stmt> body,
    List<ParameterDefault?>? defaults = null
) : Declaration, IScopeNode, IFunctionNode
{
    public SourceSpan Span { get; internal set; }
    public Token Name { get; } = name;
    public List<Token> Parameters { get; } = parameters;

    /// <summary>One entry per parameter: its default value, or null if it must be passed.</summary>
    public List<ParameterDefault?> Defaults { get; } =
        defaults ?? parameters.Select(_ => (ParameterDefault?)null).ToList();

    public List<Stmt> Body { get; } = body;
    public int SlotCount { get; set; }
    public string[] SlotNames { get; set; } = [];

    /// <summary>The last parameter is written "...name" and collects the remaining arguments as a list.</summary>
    public bool HasRest { get; init; }

    public List<TypeHint?> ParameterHints { get; init; } = [];

    public TypeHint? ReturnHint { get; init; }

    public int[] HintedParameters { get; set; } = [];

    public int RequiredCount { get; set; }
    public bool IsGenerator { get; set; }

    /// <summary>
    /// For the init the parser makes for a data class: the field names as written, of which
    /// <see cref="Parameters"/> are copies; empty for any other function.
    /// </summary>
    public List<Token> DataFields { get; init; } = [];

    /// <summary>For methods: declared 'static', so called on the class rather than an instance.</summary>
    public bool IsStatic { get; init; }

    /// <summary>For methods: a getter, 'name { ... }', which runs when the property is read.</summary>
    public bool IsGetter { get; init; }

    /// <summary>In a trait: a method with no body, which a class taking the trait must have.</summary>
    public bool IsRequired { get; init; }

    /// <summary>
    /// For methods: a setter, 'set name(value) { ... }', which runs when the property is assigned.
    /// <see cref="SetKeyword"/> is the 'set', a plain identifier to the scanner.
    /// </summary>
    public bool IsSetter => SetKeyword != null;

    public Token? SetKeyword { get; init; }

    /// <summary>The '//' comment lines directly above it, which help() shows; set by <see cref="Parser.DocComments"/>.</summary>
    public string? Documentation { get; set; }

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitFunction(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitFunction(this);
}

public class IfStmt(Expr condition, Stmt thenBranch, Stmt? elseBranch) : Stmt
{
    public Expr Condition { get; } = condition;
    public Stmt ThenBranch { get; } = thenBranch;
    public Stmt? ElseBranch { get; } = elseBranch;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitIfStmt(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitIfStmt(this);
}

/// <summary>A for loop. The initializer's variable lives in the loop's own scope.</summary>
public class ForStatement(
    Token keyword,
    Stmt? initializer,
    Expr? condition,
    Stmt? increment,
    Stmt body
) : Stmt, IScopeNode
{
    public SourceSpan Span { get; internal set; }
    public Token Keyword { get; } = keyword;
    public Stmt? Initializer { get; } = initializer;
    public Expr? Condition { get; } = condition;
    public Stmt? Increment { get; } = increment;
    public Stmt Body { get; } = body;

    /// <summary>For `outer: while (...)`: the label `break outer` and `continue outer` name; null when unlabelled.</summary>
    public Token? Label { get; internal set; }
    public int SlotCount { get; set; }
    public string[] SlotNames { get; set; } = [];

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitFor(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitFor(this);
}

public class WhileStmt(Token keyword, Expr condition, Stmt body) : Stmt
{
    /// <summary>The 'while', which a limit stopping the loop names as its place.</summary>
    public Token Keyword { get; } = keyword;
    public Expr Condition { get; } = condition;
    public Stmt Body { get; } = body;

    /// <summary>For `outer: while (...)`: the label `break outer` and `continue outer` name; null when unlabelled.</summary>
    public Token? Label { get; internal set; }

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitWhile(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitWhile(this);
}

public class BlockStmt(List<Stmt> statements) : Stmt, IScopeNode
{
    public SourceSpan Span { get; internal set; }
    public List<Stmt> Statements { get; } = statements;
    public int SlotCount { get; set; }
    public string[] SlotNames { get; set; } = [];

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitBlock(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitBlock(this);
}

/// <summary>A return in a function with a return hint: what its value is checked against.</summary>
/// <param name="Function">The function as the error names it.</param>
/// <param name="Depth">How many scopes out from the return the function was declared, where its hint is read.</param>
public sealed record ReturnCheck(TypeHint Hint, string Function, int Depth);

public class ReturnStmt(Token keyword, Expr? value) : Stmt
{
    /// <summary>Set by the resolver when the function has a return hint to check; otherwise null.</summary>
    public ReturnCheck? Check { get; internal set; }

    public Token Keyword { get; } = keyword;
    public Expr? Value { get; } = value;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitReturn(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitReturn(this);
}

public class BreakStmt(Token keyword) : Stmt
{
    public Token Keyword { get; } = keyword;

    /// <summary>For `break outer`: the loop's label; null for the innermost loop.</summary>
    public Token? Label { get; init; }

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitBreak(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitBreak(this);
}

public class ContinueStmt(Token keyword) : Stmt
{
    public Token Keyword { get; } = keyword;

    /// <summary>For `continue outer`: the loop's label; null for the innermost loop.</summary>
    public Token? Label { get; init; }

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitContinue(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitContinue(this);
}

public class VarStmt(Token name, Expr? initializer) : Declaration
{
    public Token Name { get; } = name;
    public Expr? Initializer { get; } = initializer;

    /// <summary>"let names: list": the hint after the name.</summary>
    public TypeHint? Hint { get; init; }

    /// <summary>Declared with 'const': the resolver refuses assigning it again.</summary>
    public bool IsConst { get; init; }

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitVar(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitVar(this);
}

/// <summary>
/// "balance: number = 0" in a class body: sets the field on 'self' (the slot of the enclosing
/// scope) to the value, or nil, when an instance is made. Only ever in a class's
/// <see cref="ClassStmt.FieldInitializer"/>.
/// </summary>
public class FieldStmt(Token name, Expr? value) : Stmt
{
    public Token Name { get; } = name;
    public Expr? Value { get; } = value;
    public TypeHint? Hint { get; init; }

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitField(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitField(this);
}

public class ClassStmt(Token name, VariableExpr? superclass, List<FunctionStmt> methods)
    : Declaration
{
    public SourceSpan Span { get; internal set; }
    public Token Name { get; } = name;
    public VariableExpr? Superclass { get; } = superclass;
    public List<FunctionStmt> Methods { get; } = methods;

    /// <summary>"balance = 0": the fields declared in the class body, in order.</summary>
    public List<FieldStmt> Fields { get; init; } = [];

    /// <summary>
    /// A method the parser makes from <see cref="Fields"/>, with no parameters and the fields as its
    /// body, which sets them on each new instance before 'init' runs; null without fields. It is
    /// resolved as a method but isn't one of <see cref="Methods"/>, so scripts can't call it.
    /// </summary>
    public FunctionStmt? FieldInitializer { get; init; }

    /// <summary>The '//' comment lines directly above it, which help() shows; set by <see cref="Parser.DocComments"/>.</summary>
    public string? Documentation { get; set; }

    /// <summary>
    /// For "data class Line(product, qty) { ... }": the word 'data', which the scanner sees as a
    /// plain name. A data class's fields are its parameters, set by an 'init' the parser makes
    /// (the first of <see cref="Methods"/>), and can't be changed after; instances are equal when
    /// their fields are, print as "Line(product: "tea", qty: 2)" and have with(changes).
    /// </summary>
    public Token? DataKeyword { get; init; }

    public bool IsData => DataKeyword != null;

    /// <summary>For a data class: its fields, the parameters after its name, in order.</summary>
    public List<Token> DataFields { get; init; } = [];

    /// <summary>"with Comparable, shapes.Named": the word 'with', matched by its lexeme; null without traits.</summary>
    public Token? WithKeyword { get; init; }

    /// <summary>The traits after 'with', each a <see cref="VariableExpr"/> or a <see cref="GetExpr"/> into a module.</summary>
    public List<Expr> Traits { get; init; } = [];

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitClass(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitClass(this);
}

/// <summary>
/// "enum Status { Pending, Shipped = 5, Delivered }": a set of named values. 'enum' is matched by
/// its lexeme, so it isn't a reserved word.
/// </summary>
public class EnumStmt(Token keyword, Token name, List<EnumMemberNode> members) : Declaration
{
    public SourceSpan Span { get; internal set; }

    /// <summary>The word 'enum', which the scanner sees as a plain name.</summary>
    public Token Keyword { get; } = keyword;

    public Token Name { get; } = name;
    public List<EnumMemberNode> Members { get; } = members;

    /// <summary>The '//' comment lines directly above it, which help() shows; set by <see cref="Parser.DocComments"/>.</summary>
    public string? Documentation { get; set; }

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitEnum(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitEnum(this);
}

/// <summary>
/// "trait Comparable { compare(other); lessThan(other) { ... } }": methods a class takes with
/// "class Money with Comparable". A method without a body is required, and the class must have
/// it; one with a body (or a getter) is a default, copied into the class unless it has its own.
/// 'trait' is matched by its lexeme, so it isn't a reserved word.
/// </summary>
public class TraitStmt(Token keyword, Token name, List<FunctionStmt> methods) : Declaration
{
    public SourceSpan Span { get; internal set; }

    /// <summary>The word 'trait', which the scanner sees as a plain name.</summary>
    public Token Keyword { get; } = keyword;

    public Token Name { get; } = name;

    /// <summary>Required methods (<see cref="FunctionStmt.IsRequired"/>) and defaults, in order.</summary>
    public List<FunctionStmt> Methods { get; } = methods;

    /// <summary>The '//' comment lines directly above it, which help() shows; set by <see cref="Parser.DocComments"/>.</summary>
    public string? Documentation { get; set; }

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitTrait(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitTrait(this);
}

/// <summary>A member of an enum and its whole-number value, given ("Low = 1") or counted on from the one before.</summary>
/// <param name="ValueToken">The number written after '=', or null when the value was counted.</param>
public sealed record EnumMemberNode(Token Name, long Value, Token? ValueToken);

public class CallExpr(Expr callee, Token paren, List<Expr> arguments) : Expr
{
    public Expr Callee { get; } = callee;
    public Token Paren { get; } = paren;
    public List<Expr> Arguments { get; } = arguments;

    /// <summary>Some argument is "...list", so the count is known only once they are evaluated.</summary>
    public bool HasSpread { get; } = arguments.Exists(a => a is SpreadExpr);

    /// <summary>
    /// For `f(x, timeout: 5)`: per argument, the parameter it names, or null for one given by
    /// position; null when no argument is named. Named arguments follow the others.
    /// </summary>
    public List<Token?>? Names { get; init; }

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitCall(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) => interpreter.VisitCall(this);
}

public class AssignmentExpr(Token name, Expr value) : VariableReference
{
    public Token Name { get; } = name;
    public Expr Value { get; } = value;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitAssignment(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitAssignment(this);
}

public class BinaryExpr(Expr left, Token op, Expr right) : Expr
{
    public Expr Left { get; } = left;
    public Token Operator { get; } = op;
    public Expr Right { get; } = right;

    /// <summary>
    /// For `x is number`: the built-in type's name (one of <see cref="TypeHint.BuiltinNames"/>, or
    /// "nil" for `x is nil`), which is checked as a hint is, not evaluated; null otherwise.
    /// </summary>
    public string? BuiltinType { get; } =
        op.Type == TokenType.IS ? TypeHint.BuiltinTypeOf(right) : null;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitBinary(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitBinary(this);
}

public class LogicalExpr(Expr left, Token op, Expr right) : Expr
{
    public Expr Left { get; } = left;
    public Token Operator { get; } = op;
    public Expr Right { get; } = right;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitLogical(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitLogical(this);
}

public class GroupingExpr(Expr expression) : Expr
{
    public Expr Expression { get; } = expression;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitGrouping(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitGrouping(this);
}

public class LiteralExpr(SmoltObject value) : Expr
{
    public SmoltObject Value { get; } = value;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitLiteral(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitLiteral(this);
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

    internal override SmoltObject Evaluate(Interpreter interpreter) => interpreter.VisitUnary(this);
}

public class VariableExpr(Token name) : VariableReference
{
    public Token Name { get; } = name;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitVariable(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitVariable(this);
}

public class LambdaExpression(
    Token keyword,
    List<Token> parameters,
    List<Stmt> body,
    List<ParameterDefault?>? defaults = null
) : Expr, IScopeNode, IFunctionNode
{
    public SourceSpan Span { get; internal set; }
    public Token Keyword { get; } = keyword;
    public List<Token> Parameters { get; } = parameters;

    /// <summary>One entry per parameter: its default value, or null if it must be passed.</summary>
    public List<ParameterDefault?> Defaults { get; } =
        defaults ?? parameters.Select(_ => (ParameterDefault?)null).ToList();

    public List<Stmt> Body { get; } = body;
    public int SlotCount { get; set; }
    public string[] SlotNames { get; set; } = [];

    /// <summary>The last parameter is written "...name" and collects the remaining arguments as a list.</summary>
    public bool HasRest { get; init; }

    public List<TypeHint?> ParameterHints { get; init; } = [];

    public TypeHint? ReturnHint { get; init; }

    public int[] HintedParameters { get; set; } = [];

    public int RequiredCount { get; set; }
    public bool IsGenerator { get; set; }

    /// <summary>For a lambda a 'let' holds: the comment lines above the 'let', which help() shows.</summary>
    public string? Documentation { get; set; }

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitLambda(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitLambda(this);
}

public class GetExpr(Expr obj, Token name, bool optional = false) : Expr
{
    /// <summary>The class whose body it is written in, if any, which may use its '_' members; set by the resolver.</summary>
    public ClassStmt? InsideClass { get; internal set; }

    public Expr Object { get; } = obj;
    public Token Name { get; } = name;

    /// <summary>Written "?.": a nil object skips the rest of its <see cref="OptionalChainExpr"/>.</summary>
    public bool Optional { get; } = optional;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitGet(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) => interpreter.VisitGet(this);
}

public class SetExpr(Expr obj, Token name, Expr value) : Expr
{
    /// <summary>The class whose body it is written in, if any, which may use its '_' members; set by the resolver.</summary>
    public ClassStmt? InsideClass { get; internal set; }

    public Expr Object { get; } = obj;
    public Token Name { get; } = name;
    public Expr Value { get; } = value;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitSet(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) => interpreter.VisitSet(this);
}

/// <summary>list[index]. Bracket is the '[' token, used for error locations.</summary>
public class IndexExpr(Expr obj, Token bracket, Expr index, bool optional = false) : Expr
{
    public Expr Object { get; } = obj;
    public Token Bracket { get; } = bracket;
    public Expr Index { get; } = index;

    /// <summary>Written "?.[": a nil object skips the rest of its <see cref="OptionalChainExpr"/>.</summary>
    public bool Optional { get; } = optional;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitIndex(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) => interpreter.VisitIndex(this);
}

/// <summary>
/// A chain of member reads, indexes and calls with a "?." in it, such as a?.b.c(): when the value
/// left of a "?." is nil, the rest of the chain is skipped and the whole chain is nil.
/// </summary>
public class OptionalChainExpr(Expr expression) : Expr
{
    public Expr Expression { get; } = expression;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitOptionalChain(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitOptionalChain(this);
}

/// <summary>list[index] = value.</summary>
public class IndexSetExpr(Expr obj, Token bracket, Expr index, Expr value) : Expr
{
    public Expr Object { get; } = obj;
    public Token Bracket { get; } = bracket;
    public Expr Index { get; } = index;
    public Expr Value { get; } = value;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitIndexSet(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitIndexSet(this);
}

public class ThisExpr(Token keyword) : VariableReference
{
    public Token Keyword { get; } = keyword;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitThis(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) => interpreter.VisitThis(this);
}

public class SuperExpr(Token keyword, Token method) : VariableReference
{
    public Token Keyword { get; } = keyword;
    public Token Method { get; } = method;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitSuper(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) => interpreter.VisitSuper(this);
}

/// <summary>'base.name = value', which runs the superclass's setter.</summary>
public class SuperSetExpr(SuperExpr target, Expr value) : Expr
{
    public SuperExpr Target { get; } = target;
    public Expr Value { get; } = value;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitSuperSet(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitSuperSet(this);
}

public class ListExpr(Token token, List<Expr> items) : Expr
{
    public Token Token { get; } = token;
    public List<Expr> Items { get; } = items;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitList(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) => interpreter.VisitList(this);
}

/// <summary>
/// "...value" in a call's arguments or a list literal (a list's items go in its place), or in a map
/// literal (a map's entries go in its place).
/// </summary>
public class SpreadExpr(Token dots, Expr value) : Expr
{
    public Token Dots { get; } = dots;
    public Expr Value { get; } = value;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitSpread(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitSpread(this);
}

/// <summary>
/// A loop that may keep a pass's variables in closures, so each pass needs a scope of its own
/// when the body makes a function; set by the resolver.
/// </summary>
public interface IPassScope
{
    bool HasClosures { get; set; }
}

/// <summary>
/// "for (let x in xs) element" inside a list or map literal: the element (an item, a "...", a
/// map entry or another for or if) once for each item, as in [for (let x in xs) if (x > 0) x * 2].
/// Only a list or map literal evaluates it; on its own it is an error.
/// </summary>
public class ForElement(Token keyword, Pattern target, Expr collection, Expr body)
    : Expr,
        IScopeNode,
        IPassScope
{
    public SourceSpan Span { get; internal set; }
    public Token Keyword { get; } = keyword;
    public Pattern Target { get; } = target;
    public Expr Collection { get; } = collection;
    public Expr Body { get; } = body;

    /// <summary>For `[for (let i, x in xs) ...]`: the position or a map's key, as <see cref="ForInStmt.Position"/>.</summary>
    public Pattern? Position { get; init; }
    public bool IsConst { get; init; }
    public int SlotCount { get; set; }
    public string[] SlotNames { get; set; } = [];
    public bool HasClosures { get; set; }

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitForElement(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitForElement(this);
}

/// <summary>"if (cond) element else element" inside a list or map literal: an element only when the condition holds.</summary>
public class IfElement(Token keyword, Expr condition, Expr then, Expr? otherwise) : Expr
{
    public Token Keyword { get; } = keyword;
    public Expr Condition { get; } = condition;
    public Expr Then { get; } = then;
    public Expr? Otherwise { get; } = otherwise;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitIfElement(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitIfElement(this);
}

/// <summary>A "key: value" (or "...map") as the element of a for or if inside a map literal.</summary>
public class MapEntryElement(MapEntry entry) : Expr
{
    public MapEntry Entry { get; } = entry;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitMapEntryElement(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitMapEntryElement(this);
}

/// <summary>One "key: value" of a map literal.</summary>
/// <param name="Name">For a key written as a bare name, as in { name: "Ada" }: that name, whose text is the key.</param>
/// <param name="Key">The key; for "...map", the <see cref="SpreadExpr"/> itself, as is the value.</param>
/// <param name="KeyToken">The name, string or number the key was written as; null for a computed key or a spread.</param>
/// <remarks>A for or if in a map literal is an entry whose key and value are the <see cref="ForElement"/> or <see cref="IfElement"/>.</remarks>
public sealed record MapEntry(Expr Key, Expr Value, Token? Name, Token? KeyToken = null)
{
    public bool IsSpread => Key is SpreadExpr;

    public bool IsElement => Key is ForElement or IfElement;

    /// <summary>Written as the name alone, "{ name }": the value is the variable of that name.</summary>
    public bool IsShorthand { get; init; }
}

/// <summary>{ key: value, ... }: a map with its entries in the order written.</summary>
public class MapExpr(Token token, List<MapEntry> entries) : Expr
{
    public Token Token { get; } = token;
    public List<MapEntry> Entries { get; } = entries;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitMap(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) => interpreter.VisitMap(this);
}

/// <summary>
/// Stands in for an expression that is missing or couldn't be parsed, so the code around it
/// can still be analysed. Only produced alongside a syntax error, so it is never run.
/// </summary>
/// <summary>
/// "[a, b] = value": the value must be a list with an item for each target (or at least as many,
/// before a last "...rest"), and each target is assigned its item. The parser makes an ordinary
/// assignment for each target (a variable, field, index or nested list of targets), whose value
/// is a <see cref="DestructuredItemExpr"/>; "_" targets are left out. The value is worked out in
/// full first, so "[a, b] = [b, a]" swaps.
/// </summary>
public class DestructureAssignExpr(
    Token bracket,
    int targets,
    bool hasRest,
    List<Expr> assignments,
    Expr value
) : Expr
{
    /// <summary>The '[' of the targets, where an error unpacking the value is reported.</summary>
    public Token Bracket { get; } = bracket;

    /// <summary>How many targets there are, a rest target included.</summary>
    public int Targets { get; } = targets;

    /// <summary>Whether the last target is "...rest".</summary>
    public bool HasRest { get; } = hasRest;

    public List<Expr> Assignments { get; } = assignments;
    public Expr Value { get; } = value;

    /// <summary>
    /// For `{ name, email: e } = user`: the keys, in order, whose values the items are (read from a
    /// map, or an instance's fields; a last `...rest` item is a map of the rest); null for a list.
    /// </summary>
    public IReadOnlyList<string>? Keys { get; init; }

    /// <summary>The keys written with a name after them (`email: e`), which name no variable.</summary>
    public IReadOnlyList<Token> RenamedKeys { get; init; } = [];

    /// <summary>The keys written alone (`name`), each the variable it assigns too.</summary>
    public IReadOnlyList<Token> ShorthandKeys { get; init; } = [];

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitDestructureAssign(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitDestructureAssign(this);
}

/// <summary>The item at Index of the list a <see cref="DestructureAssignExpr"/> is unpacking, or the items from it on for a rest target.</summary>
public class DestructuredItemExpr(Token token, int index, bool rest) : Expr
{
    public Token Token { get; } = token;
    public int Index { get; } = index;
    public bool Rest { get; } = rest;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitDestructuredItem(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitDestructuredItem(this);
}

public class ErrorExpr(Token token) : Expr
{
    /// <summary>The token where the expression was expected.</summary>
    public Token Token { get; } = token;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitError(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) => interpreter.VisitError(this);
}

/// <summary>
/// "target op= value" for a variable, a field or a list or map item. The target's parts
/// (the object, the index) are evaluated once. Operator is the arithmetic operator,
/// e.g. PLUS for "+=", with the "+=" token's text and position.
/// </summary>
public class CompoundAssignExpr(Expr target, Token op, Expr value) : Expr
{
    /// <summary>A <see cref="VariableExpr"/>, <see cref="GetExpr"/>, <see cref="IndexExpr"/> or <see cref="SuperExpr"/>.</summary>
    public Expr Target { get; } = target;
    public Token Operator { get; } = op;
    public Expr Value { get; } = value;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitCompoundAssign(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitCompoundAssign(this);
}

/// <summary>condition ? thenValue : elseValue</summary>
public class ConditionalExpr(Expr condition, Token question, Expr thenValue, Expr elseValue) : Expr
{
    public Expr Condition { get; } = condition;
    public Token Question { get; } = question;
    public Expr ThenValue { get; } = thenValue;
    public Expr ElseValue { get; } = elseValue;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitConditional(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) =>
        interpreter.VisitConditional(this);
}

/// <summary>
/// "for (let pattern in collection) body". Each pass gets a fresh environment holding the
/// pattern's names, so closures made in the body keep that pass's values.
/// </summary>
public class ForInStmt(Token keyword, Pattern target, Expr collection, Stmt body)
    : Stmt,
        IScopeNode,
        IPassScope
{
    public SourceSpan Span { get; internal set; }
    public Token Keyword { get; } = keyword;
    public Pattern Target { get; } = target;
    public Expr Collection { get; } = collection;
    public Stmt Body { get; } = body;

    /// <summary>For `outer: while (...)`: the label `break outer` and `continue outer` name; null when unlabelled.</summary>
    public Token? Label { get; internal set; }

    /// <summary>
    /// For `for (let i, x in xs)`: the first name, given each item's position from 0, or for a map
    /// each key, when <see cref="Target"/> is given its value; null with one name.
    /// </summary>
    public Pattern? Position { get; init; }

    /// <summary>"for (const x in xs)": the loop variables can't be assigned in the body.</summary>
    public bool IsConst { get; init; }
    public int SlotCount { get; set; }
    public string[] SlotNames { get; set; } = [];

    /// <summary>
    /// A function or lambda is made somewhere in the body, so each pass needs a scope of its own
    /// for it to keep; otherwise one scope serves every pass. Set by the Resolver.
    /// </summary>
    public bool HasClosures { get; set; }

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitForIn(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitForIn(this);
}

/// <summary>"let [a, b] = value;": unpacks a list into new variables.</summary>
/// <summary>"let [a, b] = ...;" or "let { name, email } = ...;".</summary>
public class LetPatternStmt(Token keyword, Pattern pattern, Expr initializer) : Stmt
{
    public Token Keyword { get; } = keyword;

    /// <summary>A <see cref="ListPattern"/> or a <see cref="MapPattern"/>.</summary>
    public Pattern Pattern { get; } = pattern;
    public Expr Initializer { get; } = initializer;

    /// <summary>Written 'const': the names it binds can't be assigned again.</summary>
    public bool IsConst => Keyword.Lexeme == "const";

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitLetPattern(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitLetPattern(this);
}

/// <summary>'import "path" as name;': runs another file once and names its globals as a module.</summary>
/// <summary>
/// 'import "shapes.smolt" as shapes;', or with <see cref="DotNet"/>, 'import dotnet "System.Text" as text;',
/// which names a .NET namespace rather than a file.
/// </summary>
public class ImportStmt(Token keyword, Token path, Token alias, Token? dotNet = null) : Declaration
{
    public Token Keyword { get; } = keyword;

    /// <summary>The quoted file name, or namespace; its literal is the path as written.</summary>
    public Token Path { get; } = path;

    public Token Alias { get; } = alias;

    /// <summary>The word 'dotnet' when the import names a .NET namespace; null for a file.</summary>
    public Token? DotNet { get; } = dotNet;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitImport(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitImport(this);
}

/// <summary>"yield value", or "yield ...items" (<see cref="Spread"/>), which hands on each item.</summary>
public class YieldStmt(Token keyword, Expr? value, bool spread) : Stmt
{
    public Token Keyword { get; } = keyword;

    /// <summary>What is handed on; null for a bare "yield", which hands on nil.</summary>
    public Expr? Value { get; } = value;

    public bool Spread { get; } = spread;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitYield(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitYield(this);
}

public class ThrowStmt(Token keyword, Expr value) : Stmt
{
    public Token Keyword { get; } = keyword;
    public Expr Value { get; } = value;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitThrow(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitThrow(this);
}

/// <summary>
/// "try { ... } catch (name) { ... }"; the name is optional. When there is one, it lives in a
/// one-slot scope around the catch block.
/// </summary>
/// <summary>"try { } catch (e) { } finally { }": at least one of catch and finally is there.</summary>
public class TryStmt(
    Token keyword,
    BlockStmt body,
    List<CatchClause> catches,
    BlockStmt? finallyBody = null
) : Stmt
{
    public Token Keyword { get; } = keyword;
    public BlockStmt Body { get; } = body;

    /// <summary>The catch blocks, tried in order: the first whose type and guard fit the error runs.</summary>
    public List<CatchClause> Catches { get; } = catches;

    /// <summary>Runs however the try ends, after the catch if there is one.</summary>
    public BlockStmt? FinallyBody { get; } = finallyBody;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitTry(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitTry(this);
}

/// <summary>
/// "catch (name: Type if guard) { ... }": the name, type and guard are each optional, but a type
/// or guard needs the name. Without a type or guard it takes every error.
/// </summary>
public class CatchClause(Token keyword, Token? name, TypeHint? type, Expr? guard, BlockStmt body)
{
    public Token Keyword { get; } = keyword;

    /// <summary>The variable holding what was thrown, or an Error for the interpreter's own errors.</summary>
    public Token? Name { get; } = name;

    /// <summary>The kinds of value this catch takes, as a hint: "NetworkError", "Error | string".</summary>
    public TypeHint? Type { get; } = type;

    /// <summary>The "if" condition after the name and type, if any.</summary>
    public Expr? Guard { get; } = guard;

    public BlockStmt Body { get; } = body;

    /// <summary>Whether this catch takes any error, so a catch after it could never run.</summary>
    public bool TakesAll => Type == null && Guard == null;
}

/// <summary>
/// "using (let name = value) { ... }": runs the block, then disposes of the value however the
/// block ends. The parser makes a block holding <see cref="Variable"/> then this, so the name is
/// an ordinary local of that block; this runs the body and disposes of what the name held
/// before it.
/// </summary>
public class UsingStmt(Token keyword, VarStmt variable, BlockStmt body) : Stmt
{
    /// <summary>The 'using', a plain name to the scanner.</summary>
    public Token Keyword { get; } = keyword;
    public VarStmt Variable { get; } = variable;
    public BlockStmt Body { get; } = body;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitUsing(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitUsing(this);
}

/// <summary>"match (value) { pattern => statement ... }": runs the first arm whose pattern matches.</summary>
public class MatchStmt(Token keyword, Expr subject, List<MatchArm> arms) : Stmt
{
    public SourceSpan Span { get; internal set; }
    public Token Keyword { get; } = keyword;
    public Expr Subject { get; } = subject;
    public List<MatchArm> Arms { get; } = arms;

    public override R Accept<R>(IStmtVisitor<R> visitor) => visitor.VisitMatch(this);

    internal override Interpreter.Completion Run(Interpreter interpreter) =>
        interpreter.VisitMatch(this);
}

/// <summary>
/// "match (value) { pattern => value, ... }": the value of the first arm whose pattern
/// matches. It is a runtime error when no arm matches.
/// </summary>
public class MatchExpr(Token keyword, Expr subject, List<MatchArm> arms) : Expr
{
    public SourceSpan Span { get; internal set; }
    public Token Keyword { get; } = keyword;
    public Expr Subject { get; } = subject;
    public List<MatchArm> Arms { get; } = arms;

    public override R Accept<R>(IExprVisitor<R> visitor) => visitor.VisitMatch(this);

    internal override SmoltObject Evaluate(Interpreter interpreter) => interpreter.VisitMatch(this);
}

/// <summary>
/// One arm of a match: its own scope holds the names its pattern binds. An arm of a match
/// statement has a <see cref="Body"/>, and an arm of a match expression a <see cref="Value"/>.
/// </summary>
public class MatchArm(Pattern pattern, Expr? guard, Stmt? body, Expr? value = null) : IScopeNode
{
    public SourceSpan Span { get; internal set; }
    public Pattern Pattern { get; } = pattern;

    /// <summary>The "if" condition after the pattern, if any.</summary>
    public Expr? Guard { get; } = guard;

    public Stmt? Body { get; } = body;
    public Expr? Value { get; } = value;
    public int SlotCount { get; set; }
    public string[] SlotNames { get; set; } = [];
}

/// <summary>
/// A shape a value can be tested against, in match arms, for-in loops and "let [a, b] = ...".
/// Patterns aren't visited: the resolver and interpreter switch on their type.
/// </summary>
public abstract class Pattern
{
    /// <summary>The pattern's first token, for error locations.</summary>
    public abstract Token Token { get; }
}

/// <summary>A number, string, true, false or nil: matches an equal value.</summary>
public sealed class LiteralPattern(Token token, SmoltObject value) : Pattern
{
    public override Token Token { get; } = token;
    public SmoltObject Value { get; } = value;
}

/// <summary>"1 | 2": matches what any of its patterns does. None of them may bind a name.</summary>
public sealed class AlternativesPattern(List<Pattern> alternatives) : Pattern
{
    public override Token Token => Alternatives[0].Token;
    public List<Pattern> Alternatives { get; } = alternatives;
}

/// <summary>
/// ">= 90": matches a number on that side of a number, or a string of a string; anything else
/// doesn't fit, rather than being an error.
/// </summary>
public sealed class ComparisonPattern(Token op, SmoltObject value) : Pattern
{
    public override Token Token { get; } = op;
    public SmoltObject Value { get; } = value;

    internal bool Fits(SmoltObject subject) =>
        subject.SmoltType == Value.SmoltType
        && Token.Type switch
        {
            TokenType.LESS => subject < Value,
            TokenType.LESS_EQUAL => subject <= Value,
            TokenType.GREATER => subject > Value,
            _ => subject >= Value,
        };
}

/// <summary>"_": matches anything and binds nothing.</summary>
public sealed class WildcardPattern(Token token) : Pattern
{
    public override Token Token { get; } = token;
}

/// <summary>A name: matches anything and binds it to the name.</summary>
public sealed class BindingPattern(Token name) : Pattern
{
    public override Token Token => Name;
    public Token Name { get; } = name;

    /// <summary>The local slot the name is stored in, or -1 for a global.</summary>
    public int Slot { get; internal set; } = -1;
}

/// <summary>
/// "[p, q]": matches a list with exactly that many items, each matching its pattern. With a rest,
/// "[p, ...rest]", it matches a list of at least that many and binds the items left over as a list.
/// Items with defaults, "[p, q = 0]", may be missing from the end.
/// </summary>
public sealed class ListPattern(Token bracket, List<Pattern> items, Pattern? rest = null) : Pattern
{
    public override Token Token { get; } = bracket;
    public List<Pattern> Items { get; } = items;

    /// <summary>How many items the list must have: those before the first with a default.</summary>
    public int Required { get; } =
        items.FindIndex(i => i is DefaultPattern) is var first and >= 0 ? first : items.Count;

    /// <summary>The "...name" at the end: a <see cref="BindingPattern"/> or <see cref="WildcardPattern"/>, or null.</summary>
    public Pattern? Rest { get; } = rest;
}

/// <summary>
/// "{ name, email: address }": matches a map or an instance, binding each key's value (or field's)
/// to a name, nil when it is missing. A rest, "{ name, ...others }", binds a map of the keys (or
/// fields) not named.
/// </summary>
public sealed class MapPattern(Token brace, List<MapPatternEntry> entries, Pattern? rest = null)
    : Pattern
{
    public override Token Token { get; } = brace;
    public List<MapPatternEntry> Entries { get; } = entries;

    /// <summary>The "...name" at the end: a <see cref="BindingPattern"/> or <see cref="WildcardPattern"/>, or null.</summary>
    public Pattern? Rest { get; } = rest;
}

/// <summary>
/// "b = 0" in a list or map pattern: when the value is nil, or a list is too short to have it,
/// the default is worked out (where the names before it are already bound) and matched instead.
/// </summary>
public sealed class DefaultPattern(Pattern inner, Token equals, Expr value) : Pattern
{
    public override Token Token => Inner.Token;
    public Pattern Inner { get; } = inner;

    /// <summary>The "=".</summary>
    public Token EqualsSign { get; } = equals;
    public Expr Value { get; } = value;
}

/// <param name="Key">The key's token: a name, or a string for a key that isn't one.</param>
/// <param name="Value">What the key's value must match: usually a name, the key's own when none is given.</param>
public sealed record MapPatternEntry(Token Key, string KeyText, Pattern Value);

/// <summary>
/// "Circle c" or "shapes.Circle c": matches an instance of the class (or a subclass), then the
/// inner pattern.
/// </summary>
/// <param name="type">The class: a <see cref="VariableExpr"/>, or a <see cref="GetExpr"/> for one in a module.</param>
/// <param name="name">The class's own name, the last in "shapes.Circle".</param>
public sealed class ClassPattern(Expr type, Token name, Pattern inner) : Pattern
{
    public override Token Token => Name;
    public Expr Type { get; } = type;
    public Token Name { get; } = name;

    /// <summary>A <see cref="BindingPattern"/> or <see cref="WildcardPattern"/>.</summary>
    public Pattern Inner { get; } = inner;

    /// <summary>For `number n`: the built-in type the pattern names (see <see cref="TypeHint.BuiltinTypeOf"/>); null for a class.</summary>
    public string? BuiltinType { get; } = TypeHint.BuiltinTypeOf(type);

    /// <summary>
    /// For "Line(p, 2, _)": a pattern per field of the data class, in order; null for "Circle c".
    /// </summary>
    public List<Pattern>? Fields { get; init; }
}

/// <summary>
/// "Status.Shipped" or "shapes.Status.Shipped": a dotted name with no binding name after it, which
/// matches a value equal to the one it reads, such as an enum's member.
/// </summary>
/// <param name="value">The name as a <see cref="GetExpr"/> chain.</param>
public sealed class ValuePattern(GetExpr value) : Pattern
{
    public override Token Token => Value.Name;
    public GetExpr Value { get; } = value;
}
