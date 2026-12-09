using System.Diagnostics;

using Smolt.Ast;
using Smolt.Runtime;

namespace Smolt.Parser;

/// <summary>
/// Recursive-descent parser. Grammar, lowest to highest precedence:
/// <code>
/// expression → assignment
/// assignment → ( call "." )? IDENTIFIER "=" assignment | or
/// or         → and ( "or" and )*
/// and        → equality ( "and" equality )*
/// equality   → comparison ( ( "!=" | "==" ) comparison )*
/// comparison → term ( ( "&gt;" | "&gt;=" | "&lt;" | "&lt;=" ) term )*
/// term       → factor ( ( "-" | "+" ) factor )*
/// factor     → unary ( ( "/" | "*" | "%" ) unary )*
/// unary      → ( "!" | "-" | "++" | "--" ) unary | exponent
/// exponent   → postfix ( "^" unary )?            // right-associative
/// postfix    → call ( "++" | "--" )?
/// call       → primary ( "(" arguments? ")" | "." IDENTIFIER )*
/// primary    → … | arrow | "lambda" "(" parameters? ")" block
/// arrow      → ( "(" parameters? ")" | IDENTIFIER ) "=>" ( block | expression )
/// </code>
/// Error recovery is tuned for code being typed in the editor: a missing ';', ')' or ']'
/// at the end of a line is reported and then assumed, a missing operand becomes an
/// <see cref="ErrorExpr"/>, half-written declarations are kept, and a '{' with no matching
/// '}' is closed at the first line indented no further than the line it opened on.
/// </summary>
public class Parser
{
    private const int MaxParameters = 255;

    private readonly List<Token> tokens;
    private readonly IReporter reporter;

    // Opening braces with no matching '}' (see FindUnclosedBraces), and each line's indentation.
    private readonly HashSet<Token> unclosedBraces = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, int> lineIndent = new();

    private int current;

    // The token of the last error reported, so that one mistake isn't reported twice.
    private Token? lastErrorToken;

    public Parser(List<Token> tokens, IReporter reporter)
    {
        this.tokens = tokens;
        this.reporter = reporter;

        foreach (Token token in tokens)
            lineIndent.TryAdd(token.Line, token.Column);

        FindUnclosedBraces();
    }

    public List<Stmt> Parse()
    {
        List<Stmt> statements = [];

        while (!IsAtEnd())
        {
            int start = current;
            Stmt? stmt = Declaration();
            if (current == start)
                Advance(); // e.g. a stray '}': skip it so parsing makes progress
            else if (stmt != null)
                statements.Add(stmt);
        }

        return statements;
    }

    /// <summary>
    /// Matches braces before parsing, to find the ones never closed. A '}' that starts a line
    /// closes the innermost open '{' whose line is indented no further than it, so in
    /// <code>
    /// fun a() {
    ///   if (x) {
    ///     print 1;
    /// }
    /// </code>
    /// it is the 'if' that is missing its '}', not the function.
    /// </summary>
    private void FindUnclosedBraces()
    {
        List<Token> open = [];
        for (int i = 0; i < tokens.Count; i++)
        {
            Token token = tokens[i];
            if (token.Type == TokenType.LEFT_BRACE)
            {
                open.Add(token);
            }
            else if (token.Type == TokenType.RIGHT_BRACE && open.Count > 0)
            {
                int match = open.Count - 1;
                if (IsFirstOnLine(i))
                {
                    int byIndent = open.FindLastIndex(o => lineIndent[o.Line] <= token.Column);
                    if (byIndent >= 0)
                        match = byIndent;
                }

                for (int j = match + 1; j < open.Count; j++)
                    unclosedBraces.Add(open[j]);

                open.RemoveRange(match, open.Count - match);
            }
        }

        foreach (Token brace in open)
            unclosedBraces.Add(brace);
    }

    private bool IsFirstOnLine(int index) => index == 0 || tokens[index - 1].Line < tokens[index].Line;

    /// <summary>True when the next token starts a line indented no further than the line of a '{' with no '}'.</summary>
    private bool EndsUnclosedBlock(Token open) =>
        unclosedBraces.Contains(open)
        && IsFirstOnLine(current)
        && Peek().Column <= lineIndent[open.Line];

    private Stmt? Declaration()
    {
        try
        {
            if (Match(TokenType.CLASS)) return ClassDeclaration();
            if (Match(TokenType.FUN)) return Function("function");
            if (Match(TokenType.VAR)) return VarDeclaration();

            return Statement();
        }
        catch (ParseError)
        {
            Synchronize();
            return null;
        }
    }

    private Stmt ClassDeclaration()
    {
        Token name = Consume(TokenType.IDENTIFIER, "Expect class name.");

        VariableExpr? superclass = null;
        if (Match(TokenType.LESS))
        {
            if (Check(TokenType.IDENTIFIER))
                superclass = new VariableExpr(Advance());
            else
                Error(Peek(), "Expect superclass name.");
        }

        List<FunctionStmt> methods = [];
        if (!Check(TokenType.LEFT_BRACE))
        {
            // A header on its own ("class Circle" mid-edit): keep the class so its name resolves.
            Error(Peek(), "Expect '{' before class body.");
            return new ClassStmt(name, superclass, methods) { Span = SpanFrom(name) };
        }

        Token open = Advance();
        while (!Check(TokenType.RIGHT_BRACE) && !IsAtEnd() && !EndsUnclosedBlock(open))
        {
            int start = current;
            try
            {
                if (Check(TokenType.FUN))
                {
                    Error(Peek(), "Methods don't start with 'fun'.");
                    Advance();
                }

                methods.Add(Function("method"));
            }
            catch (ParseError)
            {
                SynchronizeClassBody();
            }

            if (current == start)
                Advance();
        }

        CloseBrace(open, "class body");
        return new ClassStmt(name, superclass, methods) { Span = SpanFrom(name) };
    }

    private FunctionStmt Function(string kind)
    {
        Token name = Consume(TokenType.IDENTIFIER, $"Expect {kind} name.");
        Consume(TokenType.LEFT_PAREN, $"Expect '(' after {kind} name.");
        List<Token> parameters = Parameters();

        if (!Check(TokenType.LEFT_BRACE))
        {
            // A header still being written: keep the name and parameters, with no body.
            Error(Peek(), $"Expect '{{' before {kind} body.");
            return new FunctionStmt(name, parameters, []) { Span = SpanFrom(name) };
        }

        List<Stmt> body = Block(Advance());
        return new FunctionStmt(name, parameters, body) { Span = SpanFrom(name) };
    }

    private List<Token> Parameters()
    {
        List<Token> parameters = [];
        if (!Check(TokenType.RIGHT_PAREN))
        {
            do
            {
                if (parameters.Count >= MaxParameters)
                    Error(Peek(), $"Can't have more than {MaxParameters} parameters.");

                if (!Check(TokenType.IDENTIFIER))
                {
                    Error(Peek(), "Expect parameter name.");
                    break;
                }

                parameters.Add(Advance());
            } while (Match(TokenType.COMMA));
        }

        ConsumeClosing(TokenType.RIGHT_PAREN, "Expect ')' after parameters.", beforeBody: true);
        return parameters;
    }

    private Stmt VarDeclaration()
    {
        Token name = Consume(TokenType.IDENTIFIER, "Expect variable name.");

        Expr? initializer = null;
        if (Match(TokenType.EQUAL))
            initializer = Expression();

        ConsumeSemicolon("Expect ';' after variable declaration.");

        return new VarStmt(name, initializer);
    }

    private Stmt Statement()
    {
        if (Match(TokenType.FOR)) return ForStatement();
        if (Match(TokenType.IF)) return IfStatement();
        if (Match(TokenType.WHILE)) return WhileStatement();
        if (Match(TokenType.PRINT)) return PrintStatement();
        if (Match(TokenType.RETURN)) return ReturnStatement();
        if (Match(TokenType.BREAK)) return BreakStatement();
        if (Match(TokenType.CONTINUE)) return ContinueStatement();
        if (Match(TokenType.LEFT_BRACE))
        {
            Token open = Previous();
            return new BlockStmt(Block(open)) { Span = SpanFrom(open) };
        }

        return ExpressionStatement();
    }

    private Stmt BreakStatement()
    {
        Token keyword = Previous();
        ConsumeSemicolon("Expect ';' after 'break'.");

        return new BreakStmt(keyword);
    }

    private Stmt ContinueStatement()
    {
        Token keyword = Previous();
        ConsumeSemicolon("Expect ';' after 'continue'.");

        return new ContinueStmt(keyword);
    }

    private Stmt ReturnStatement()
    {
        Token keyword = Previous();
        Expr? value = null;

        if (!Check(TokenType.SEMICOLON) && !Check(TokenType.RIGHT_BRACE) && !IsAtEnd())
        {
            value = Expression();
        }

        ConsumeSemicolon("Expect ';' after return value.");

        return new ReturnStmt(keyword, value);
    }

    private Stmt ForStatement()
    {
        Token forToken = Previous();

        Consume(TokenType.LEFT_PAREN, "Expect '(' after 'for'.");

        Stmt? initializer;
        if (Match(TokenType.SEMICOLON))
            initializer = null;
        else if (Match(TokenType.VAR))
            initializer = VarDeclaration();
        else
            initializer = ExpressionStatement();

        Expr? condition = null;
        if (!Check(TokenType.SEMICOLON))
            condition = Expression();

        Consume(TokenType.SEMICOLON, "Expect ';' after loop condition.");

        Expr? increment = null;
        if (!Check(TokenType.RIGHT_PAREN))
            increment = Expression();

        Consume(TokenType.RIGHT_PAREN, "Expect ')' after for clauses.");

        Stmt body = Statement();

        return new ForStatement(
            forToken,
            initializer,
            condition,
            increment == null ? null : new ExpressionStmt(increment),
            body) { Span = SpanFrom(forToken) };
    }

    private Stmt IfStatement()
    {
        Consume(TokenType.LEFT_PAREN, "Expect '(' after 'if'.");
        Expr condition = Expression();
        Consume(TokenType.RIGHT_PAREN, "Expect ')' after if condition.");

        Stmt thenBranch = Statement();
        Stmt? elseBranch = null;
        if (Match(TokenType.ELSE))
        {
            elseBranch = Statement();
        }

        return new IfStmt(condition, thenBranch, elseBranch);
    }

    private Stmt WhileStatement()
    {
        Consume(TokenType.LEFT_PAREN, "Expect '(' after 'while'.");
        Expr condition = Expression();

        Consume(TokenType.RIGHT_PAREN, "Expect ')' after while condition.");
        Stmt body = Statement();

        return new WhileStmt(condition, body);
    }

    /// <param name="open">The block's '{', already consumed.</param>
    private List<Stmt> Block(Token open)
    {
        List<Stmt> statements = [];

        while (!Check(TokenType.RIGHT_BRACE) && !IsAtEnd() && !EndsUnclosedBlock(open))
        {
            int start = current;
            Stmt? stmt = Declaration();
            if (current == start)
                Advance();
            else if (stmt != null)
                statements.Add(stmt);
        }

        CloseBrace(open, "block");
        return statements;
    }

    /// <summary>Consumes the '}' closing a block, or reports the '{' that was never closed.</summary>
    private void CloseBrace(Token open, string what)
    {
        if (Check(TokenType.RIGHT_BRACE))
            Advance();
        else
            Error(open, $"Expect a matching '}}' for this {what}.");
    }

    private Stmt PrintStatement()
    {
        Expr value = Expression();
        ConsumeSemicolon("Expect ';' after value.");
        return new PrintStmt(value);
    }

    private Stmt ExpressionStatement()
    {
        Expr expr = Expression();
        ConsumeSemicolon("Expect ';' after expression.");
        return new ExpressionStmt(expr);
    }

    private Expr Expression() => Assignment();

    private Expr Assignment()
    {
        Expr expr = Pipe();

        if (Match(TokenType.EQUAL))
        {
            Token equals = Previous();
            Expr value = Assignment();

            if (expr is VariableExpr variable)
                return new AssignmentExpr(variable.Name, value);

            if (expr is GetExpr getExpr)
                return new SetExpr(getExpr.Object, getExpr.Name, value);

            if (expr is IndexExpr index)
                return new IndexSetExpr(index.Object, index.Bracket, index.Index, value);

            Error(equals, "Invalid assignment target.");
        }

        return expr;
    }

    /// <summary>
    /// "x |> f" is f(x) and "x |> f(a)" is f(x, a): the value on the left becomes the first
    /// argument of the call on the right. Turned into an ordinary call here, so nothing after
    /// the parser needs to know about pipes.
    /// </summary>
    private Expr Pipe()
    {
        Expr expr = Or();

        while (Match(TokenType.PIPE))
        {
            Token pipe = Previous();
            Expr target = Or();
            expr = target is CallExpr call
                ? new CallExpr(call.Callee, call.Paren, [expr, .. call.Arguments])
                : new CallExpr(target, pipe, [expr]);
        }

        return expr;
    }

    private Expr Or()
    {
        Expr expr = And();

        while (Match(TokenType.OR))
        {
            Token op = Previous();
            Expr right = And();
            expr = new LogicalExpr(expr, op, right);
        }

        return expr;
    }

    private Expr And()
    {
        Expr expr = Equality();

        while (Match(TokenType.AND))
        {
            Token op = Previous();
            Expr right = Equality();
            expr = new LogicalExpr(expr, op, right);
        }

        return expr;
    }

    private Expr Equality() =>
        LeftAssociative(Comparison, TokenType.BANG_EQUAL, TokenType.EQUAL_EQUAL);

    private Expr Comparison() =>
        LeftAssociative(Term, TokenType.GREATER, TokenType.GREATER_EQUAL, TokenType.LESS, TokenType.LESS_EQUAL);

    private Expr Term() =>
        LeftAssociative(Factor, TokenType.MINUS, TokenType.PLUS);

    private Expr Factor() =>
        LeftAssociative(Unary, TokenType.SLASH, TokenType.STAR, TokenType.PERCENT);

    private Expr LeftAssociative(Func<Expr> operand, params TokenType[] operators)
    {
        Expr expr = operand();

        while (Match(operators))
        {
            Token op = Previous();
            Expr right = operand();
            expr = new BinaryExpr(expr, op, right);
        }

        return expr;
    }

    private Expr Unary()
    {
        if (Match(TokenType.BANG, TokenType.MINUS))
        {
            Token op = Previous();
            return new UnaryExpr(op, Unary());
        }

        if (Match(TokenType.PLUS_PLUS, TokenType.MINUS_MINUS))
        {
            Token op = Previous();
            Expr target = Unary();
            CheckIncrementTarget(op, target);
            return new UnaryExpr(op, target);
        }

        return Exponent();
    }

    private Expr Exponent()
    {
        Expr expr = Postfix();

        if (Match(TokenType.HAT))
        {
            Token op = Previous();
            Expr right = Unary();
            expr = new BinaryExpr(expr, op, right);
        }

        return expr;
    }

    private Expr Postfix()
    {
        Expr expr = Call();

        if (Match(TokenType.PLUS_PLUS, TokenType.MINUS_MINUS))
        {
            Token op = Previous();
            CheckIncrementTarget(op, expr);
            return new UnaryExpr(op, expr, isPostfix: true);
        }

        return expr;
    }

    private void CheckIncrementTarget(Token op, Expr target)
    {
        if (target is not (VariableExpr or IndexExpr))
            Error(op, "Invalid increment target.");
    }

    private Expr Call()
    {
        Expr expr = Primary();

        while (true)
        {
            if (Match(TokenType.LEFT_PAREN))
            {
                expr = FinishCall(expr);
            }
            else if (Match(TokenType.DOT))
            {
                // "point." while the name is still to be typed: keep "point".
                if (!Check(TokenType.IDENTIFIER))
                {
                    Error(Peek(), "Expect property name after '.'.");
                    break;
                }

                expr = new GetExpr(expr, Advance());
            }
            else if (Match(TokenType.LEFT_SQUARE))
            {
                Token bracket = Previous();
                Expr index = Expression();
                ConsumeClosing(TokenType.RIGHT_SQUARE, "Expect ']' after index.");
                expr = new IndexExpr(expr, bracket, index);
            }
            else
                break;
        }

        return expr;
    }

    private Expr FinishCall(Expr callee)
    {
        List<Expr> arguments = [];
        if (!Check(TokenType.RIGHT_PAREN))
        {
            do
            {
                if (arguments.Count >= MaxParameters)
                    Error(Peek(), $"Can't have more than {MaxParameters} arguments.");

                arguments.Add(Expression());
            } while (Match(TokenType.COMMA));
        }

        Token paren = ConsumeClosing(TokenType.RIGHT_PAREN, "Expect ')' after arguments.");
        return new CallExpr(callee, paren, arguments);
    }

    private Expr Primary()
    {
        if (Match(TokenType.FALSE)) return new LiteralExpr(SmoltObject.False);
        if (Match(TokenType.TRUE)) return new LiteralExpr(SmoltObject.True);
        if (Match(TokenType.NIL)) return new LiteralExpr(SmoltObject.Nil);

        if (Match(TokenType.NUMBER, TokenType.STRING))
            return new LiteralExpr(Previous().Literal!);

        if (Match(TokenType.SUPER))
        {
            Token keyword = Previous();
            Consume(TokenType.DOT, "Expect '.' after 'base'.");
            Token method = Consume(TokenType.IDENTIFIER, "Expect superclass method name.");
            return new SuperExpr(keyword, method);
        }

        if (Match(TokenType.THIS)) return new ThisExpr(Previous());

        if (IsArrowAhead())
            return Arrow();

        if (Match(TokenType.IDENTIFIER)) return new VariableExpr(Previous());

        if (Match(TokenType.LEFT_PAREN))
        {
            Expr expr = Expression();
            ConsumeClosing(TokenType.RIGHT_PAREN, "Expect ')' after expression.");
            return new GroupingExpr(expr);
        }

        if (Match(TokenType.LAMBDA))
            return Lambda();

        if (Match(TokenType.LEFT_SQUARE))
            return List();

        // Something that can follow an expression means the expression is missing ("a + ;"):
        // stand in for it and carry on. Anything else is unexpected, so give up on the statement.
        ParseError error = Error(Peek(), "Expect expression.");
        if (CanFollowExpression())
            return new ErrorExpr(Peek());

        throw error;
    }

    private bool CanFollowExpression() =>
        Peek().Type is TokenType.SEMICOLON or TokenType.RIGHT_PAREN or TokenType.RIGHT_SQUARE
            or TokenType.RIGHT_BRACE or TokenType.COMMA or TokenType.EOF
        || current > 0 && Peek().Line > Previous().Line && StartsStatement(Peek().Type);

    private static bool StartsStatement(TokenType type) => type is TokenType.CLASS or TokenType.FUN
        or TokenType.VAR or TokenType.FOR or TokenType.IF or TokenType.WHILE or TokenType.PRINT
        or TokenType.RETURN or TokenType.BREAK or TokenType.CONTINUE;

    private Expr List()
    {
        Token opening = Previous();
        List<Expr> items = [];
        if (!Check(TokenType.RIGHT_SQUARE))
        {
            do
            {
                items.Add(Expression());
            } while (Match(TokenType.COMMA));
        }

        ConsumeClosing(TokenType.RIGHT_SQUARE, "Expect ']' after list.");

        return new ListExpr(opening, items);
    }

    /// <summary>
    /// True when the next tokens start an arrow function: "x =>" or "(" names ")" "=>".
    /// A bounded look-ahead, so "(x)" on its own is still a grouping.
    /// </summary>
    private bool IsArrowAhead()
    {
        if (Check(TokenType.IDENTIFIER))
            return PeekAt(1).Type == TokenType.ARROW;

        if (!Check(TokenType.LEFT_PAREN))
            return false;

        int i = current + 1;
        if (tokens[i].Type == TokenType.IDENTIFIER)
        {
            i++;
            while (tokens[i].Type == TokenType.COMMA && tokens[i + 1].Type == TokenType.IDENTIFIER)
                i += 2;
        }

        return tokens[i].Type == TokenType.RIGHT_PAREN && tokens[i + 1].Type == TokenType.ARROW;
    }

    /// <summary>
    /// An arrow function. With a block body it works like a lambda; with an expression
    /// body, the expression is returned, so "(x) => x * 2" is "lambda (x) { return x * 2; }".
    /// </summary>
    private Expr Arrow()
    {
        Token start = Peek();
        List<Token> parameters;
        if (Match(TokenType.LEFT_PAREN))
            parameters = Parameters();
        else
            parameters = [Advance()];

        Token arrow = Consume(TokenType.ARROW, "Expect '=>' after parameters.");

        List<Stmt> body;
        if (Check(TokenType.LEFT_BRACE))
        {
            body = Block(Advance());
        }
        else
        {
            Expr value = Expression();
            body = [new ReturnStmt(arrow, value)];
        }

        return new LambdaExpression(start, parameters, body) { Span = SpanFrom(start) };
    }

    private Token PeekAt(int distance) => tokens[Math.Min(current + distance, tokens.Count - 1)];

    private Expr Lambda()
    {
        Token keyword = Previous();
        Consume(TokenType.LEFT_PAREN, "Expect '(' after 'lambda'.");
        List<Token> parameters = Parameters();
        Token open = Consume(TokenType.LEFT_BRACE, "Expect '{' before lambda body.");
        List<Stmt> body = Block(open);

        return new LambdaExpression(keyword, parameters, body) { Span = SpanFrom(keyword) };
    }

    /// <summary>The span from a start token to the last token consumed.</summary>
    private SourceSpan SpanFrom(Token start) => SourceSpan.From(start, Previous());

    /// <summary>
    /// Skips to the next statement boundary after a syntax error. A '}' is never
    /// consumed, so an error inside a block doesn't lose the enclosing function.
    /// </summary>
    private void Synchronize()
    {
        if (Peek().Type != TokenType.RIGHT_BRACE)
            Advance();

        while (!IsAtEnd())
        {
            if (current > 0 && Previous().Type == TokenType.SEMICOLON)
                return;

            switch (Peek().Type)
            {
                case TokenType.CLASS:
                case TokenType.FUN:
                case TokenType.VAR:
                case TokenType.FOR:
                case TokenType.IF:
                case TokenType.WHILE:
                case TokenType.PRINT:
                case TokenType.RETURN:
                case TokenType.BREAK:
                case TokenType.CONTINUE:
                case TokenType.RIGHT_BRACE:
                    return;
            }

            Advance();
        }
    }

    /// <summary>
    /// Skips a class member that didn't parse, up to the next line that looks like a
    /// method ("name("), a declaration keyword or the class's '}'.
    /// </summary>
    private void SynchronizeClassBody()
    {
        if (!Check(TokenType.RIGHT_BRACE))
            Advance();

        while (!IsAtEnd() && !Check(TokenType.RIGHT_BRACE))
        {
            bool methodStart = Check(TokenType.IDENTIFIER) && IsFirstOnLine(current)
                               && tokens[current + 1].Type == TokenType.LEFT_PAREN;
            if (methodStart || Peek().Type is TokenType.FUN or TokenType.CLASS or TokenType.VAR)
                return;

            Advance();
        }
    }

    /// <summary>
    /// Consumes a ';'. When it's missing at the end of a line (or before a '}' or the end of
    /// the file), reports it after the line's last token and carries on as if it were there,
    /// so the statement is kept. Otherwise the code is too confused to keep, so this throws.
    /// </summary>
    private void ConsumeSemicolon(string message)
    {
        if (Match(TokenType.SEMICOLON))
            return;

        Token next = Peek();
        if (next.Type == TokenType.EOF)
        {
            Error(next, message);
            return;
        }

        if (next.Type == TokenType.RIGHT_BRACE || next.Line > Previous().Line)
        {
            // Already reported here, e.g. "let a =" followed by a new statement.
            if (!ReferenceEquals(lastErrorToken, next))
                ErrorAfter(Previous(), message);
            return;
        }

        throw Error(next, message);
    }

    /// <summary>
    /// Consumes a closing ')' or ']'. When it's missing before a ';', '}', the end of the line
    /// or (for parameters) the body's '{', reports it and assumes it; otherwise throws.
    /// </summary>
    /// <returns>The closing token, or the last token consumed if it was assumed.</returns>
    private Token ConsumeClosing(TokenType type, string message, bool beforeBody = false)
    {
        if (Check(type))
            return Advance();

        Token next = Peek();
        bool assume = next.Type is TokenType.SEMICOLON or TokenType.RIGHT_BRACE or TokenType.EOF
                      || beforeBody && next.Type == TokenType.LEFT_BRACE
                      || current > 0 && next.Line > Previous().Line;

        ParseError error = Error(next, message);
        if (!assume)
            throw error;

        return Previous();
    }

    /// <summary>Reports an error at a token; throw the result to unwind to the next statement.</summary>
    private ParseError Error(Token token, string message)
    {
        string where = token.Type == TokenType.EOF ? " at end" : $" at '{token.Lexeme}'";
        Report(token, new Diagnostic(
            DiagnosticKind.Syntax, token.Line, token.Column, token.Lexeme.Length, message, where));
        return new ParseError(token, message);
    }

    /// <summary>Reports something missing after a token, such as the ';' at the end of its line.</summary>
    private void ErrorAfter(Token token, string message) =>
        Report(token, new Diagnostic(
            DiagnosticKind.Syntax, token.Line, token.Column, token.Lexeme.Length, message, $" after '{token.Lexeme}'"));

    private void Report(Token token, Diagnostic diagnostic)
    {
        // One mistake can trip several checks at the same token: report only the first.
        if (ReferenceEquals(token, lastErrorToken))
            return;

        lastErrorToken = token;
        reporter.Report(diagnostic);
    }

    private Token Consume(TokenType type, string message)
    {
        if (Check(type)) return Advance();

        throw Error(Peek(), message);
    }

    private bool Match(params TokenType[] tokensToMatch)
    {
        foreach (TokenType type in tokensToMatch)
        {
            if (Check(type))
            {
                Advance();
                return true;
            }
        }

        return false;
    }

    private bool Check(TokenType token)
    {
        if (IsAtEnd()) return false;
        return Peek().Type == token;
    }

    private Token Advance()
    {
        if (!IsAtEnd())
            current++;
        return Previous();
    }

    [DebuggerStepThrough]
    private bool IsAtEnd() => Peek().Type == TokenType.EOF;

    private Token Peek() => tokens[current];

    private Token Previous() => tokens[current - 1];
}
