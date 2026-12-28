using System.Diagnostics;
using Smolt.Ast;
using Smolt.Runtime;

namespace Smolt.Parser;

/// <summary>
/// Recursive-descent parser. Grammar, lowest to highest precedence:
/// <code>
/// expression  → assignment
/// assignment  → target ( "=" | "+=" | "-=" | "*=" | "/=" | "%=" ) assignment | conditional
/// conditional → coalesce ( "?" expression ":" conditional )?
/// coalesce    → pipe ( "??" pipe )*
/// pipe        → or ( "|&gt;" or )*
/// or          → and ( "or" and )*
/// and        → equality ( "and" equality )*
/// equality   → comparison ( ( "!=" | "==" ) comparison )*
/// comparison → term ( ( "&gt;" | "&gt;=" | "&lt;" | "&lt;=" ) term )*
/// term       → factor ( ( "-" | "+" ) factor )*
/// factor     → unary ( ( "/" | "*" | "%" ) unary )*
/// unary      → ( "!" | "-" | "++" | "--" ) unary | exponent
/// exponent   → postfix ( "**" unary )?            // right-associative
/// postfix    → call ( "++" | "--" )?
/// call       → primary ( "(" arguments? ")" | "." IDENTIFIER )*
/// primary    → … | arrow | interpolated string | match
/// match      → "match" "(" expression ")" "{" ( pattern ( "if" expression )? "=&gt;" expression ( "," | newline ) )* "}"
/// arrow      → ( "(" parameters? ")" ( ":" hint )? | IDENTIFIER ) "=>" ( block | expression )
/// parameters → parameter ( "," parameter )*      parameter → IDENTIFIER ( "=" expression )?
/// pattern    → "_" | literal | "-" NUMBER | "[" patterns? "]" | IDENTIFIER IDENTIFIER | IDENTIFIER
/// </code>
/// Compound assignment, "??", interpolated strings and pipes need nothing new after the
/// parser except <see cref="CompoundAssignExpr"/> (so a target's parts are evaluated once):
/// "??" is a <see cref="LogicalExpr"/> and an interpolated string is a chain of '+'.
/// A statement ends at a ';' or at the end of its line, so ';' is only needed between two
/// statements on one line. A line break inside brackets doesn't end anything, and outside
/// them only '(', '[', '-', '++' and '--' (which could also start a statement) end the
/// expression when they start a line: anything else there, such as '.', '+' or '|&gt;', carries it on.
/// Error recovery is tuned for code being typed in the editor: a missing ')' or ']'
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

    private readonly SortedSet<int> statementLines = [];
    private readonly List<OldFormPrint> oldFormPrints = [];
    private readonly List<OldFormLambda> oldFormLambdas = [];
    private readonly List<WrongNot> wrongNots = [];

    private int current;

    // How many brackets deep the parser is in the current statement: a line break inside
    // them never ends an expression. A block, such as a lambda's body, starts again at 0.
    private int nesting;

    // The nesting of a match arm's guard being read, where "x =>" ends the guard rather than
    // starting an arrow function; -1 outside one.
    private int guardNesting = -1;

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

    /// <summary>
    /// The lines a statement other than a block starts on, which are the lines the debugger can
    /// pause on. Filled in by <see cref="Parse"/>.
    /// </summary>
    public IReadOnlyCollection<int> StatementLines => statementLines;

    /// <summary>Each "print x" written the old way, for the quick fix that rewrites it as a call.</summary>
    public IReadOnlyList<OldFormPrint> OldFormPrints => oldFormPrints;

    /// <summary>Each `lambda (x) { ... }` written the old way, for the quick fix that rewrites it as an arrow.</summary>
    public IReadOnlyList<OldFormLambda> OldFormLambdas => oldFormLambdas;

    /// <summary>Each 'not' used as an operator, for the quick fix that writes '!'.</summary>
    public IReadOnlyList<WrongNot> WrongNots => wrongNots;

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
    ///     print(1);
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

    private bool IsFirstOnLine(int index) =>
        index == 0 || tokens[index - 1].Line < tokens[index].Line;

    /// <summary>True when the next token starts a line indented no further than the line of a '{' with no '}'.</summary>
    private bool EndsUnclosedBlock(Token open) =>
        unclosedBraces.Contains(open)
        && IsFirstOnLine(current)
        && Peek().Column <= lineIndent[open.Line];

    private Stmt? Declaration()
    {
        Token start = Peek();
        Stmt? stmt = DeclarationAt();
        if (stmt is { Line: 0 })
        {
            stmt.Line = start.Line;
            stmt.File = start.File;
        }

        return Stamped(stmt);
    }

    private Stmt? DeclarationAt()
    {
        try
        {
            if (Match(TokenType.CLASS))
                return ClassDeclaration();
            if (IsDataClassAhead())
            {
                Token data = Advance();
                Advance(); // class
                return ClassDeclaration(data);
            }
            if (IsEnumAhead())
                return EnumDeclaration(Advance());
            if (IsTraitAhead())
                return TraitDeclaration(Advance());
            if (Match(TokenType.IMPORT))
                return ImportDeclaration();
            if (Match(TokenType.FUN))
                return Function("function");
            if (Match(TokenType.VAR))
                return
                    Check(TokenType.LEFT_SQUARE)
                    || Check(TokenType.LEFT_BRACE)
                    || IsFieldsPatternAhead(0)
                    ? LetPattern()
                    : VarDeclaration();

            return Statement();
        }
        catch (ParseError)
        {
            Synchronize();
            return null;
        }
    }

    /// <summary>
    /// 'import "path" as name;' or 'import dotnet "Namespace" as name;', after the 'import'.
    /// 'dotnet' is matched by its lexeme, as 'as' is, so it isn't a reserved word.
    /// </summary>
    private Stmt ImportDeclaration()
    {
        Token keyword = Previous();
        Token? dotNet = Check(TokenType.IDENTIFIER) && Peek().Lexeme == "dotnet" ? Advance() : null;
        if (!Check(TokenType.STRING))
        {
            throw Error(
                Peek(),
                dotNet == null
                    ? "Expect a file name in quotes after 'import'."
                    : "Expect a .NET namespace in quotes after 'import dotnet'."
            );
        }

        Token path = Advance();
        if (!(Check(TokenType.IDENTIFIER) && Peek().Lexeme == "as"))
            throw Error(
                Peek(),
                dotNet == null
                    ? "Expect 'as' and a name after the file name."
                    : "Expect 'as' and a name after the namespace."
            );

        Advance();
        Token alias = Consume(TokenType.IDENTIFIER, "Expect a name for the module after 'as'.");
        ConsumeSemicolon("Expect ';' after the import.");
        return new ImportStmt(keyword, path, alias, dotNet);
    }

    /// <param name="data">For "data class Name(fields) { ... }": the word 'data'.</param>
    private Stmt ClassDeclaration(Token? data = null)
    {
        Token name = Consume(TokenType.IDENTIFIER, "Expect class name.");

        FunctionStmt? dataInit = null;
        if (data != null)
            dataInit = DataInitializer(name);

        VariableExpr? superclass = null;
        if (data != null && Check(TokenType.LESS))
            Error(Peek(), "A data class can't inherit from another class.");
        if (Match(TokenType.LESS))
        {
            if (Check(TokenType.IDENTIFIER))
                superclass = new VariableExpr(Advance());
            else
                Error(Peek(), "Expect superclass name.");
        }

        (Token? withKeyword, List<Expr> traits) = TraitList();

        List<FunctionStmt> methods = [];
        List<FieldStmt> fields = [];
        if (!Check(TokenType.LEFT_BRACE))
        {
            // A data class needs no body: "data class Point(x, y)". Any other header on its own
            // ("class Circle" mid-edit) is kept so its name resolves.
            bool headerEnds =
                IsAtEnd()
                || Peek().Line != Previous().Line
                || Check(TokenType.SEMICOLON)
                || Check(TokenType.RIGHT_BRACE);
            if (dataInit != null && headerEnds)
                Match(TokenType.SEMICOLON);
            else
                Error(Peek(), "Expect '{' before class body.");
            if (dataInit != null)
                methods.Add(dataInit);
            return new ClassStmt(name, superclass, methods)
            {
                Span = SpanFrom(name),
                DataKeyword = data,
                DataFields = dataInit?.DataFields ?? [],
                WithKeyword = withKeyword,
                Traits = traits,
            };
        }

        Token open = Advance();
        while (!Check(TokenType.RIGHT_BRACE) && !IsAtEnd() && !EndsUnclosedBlock(open))
        {
            int start = current;
            try
            {
                bool isStatic = Match(TokenType.STATIC);
                if (IsFieldAhead())
                {
                    if (isStatic)
                        Error(
                            Previous(),
                            "A field can't be static; use a static getter for a class's value."
                        );
                    fields.Add(Field());
                    continue;
                }

                if (Check(TokenType.FUN))
                {
                    Error(Peek(), "Methods don't start with 'fun'.");
                    Advance();
                }

                methods.Add(Method(isStatic));
            }
            catch (ParseError)
            {
                SynchronizeClassBody();
            }

            if (current == start)
                Advance();
        }

        CloseBrace(open, "class body");
        if (dataInit != null)
        {
            foreach (FunctionStmt method in methods)
            {
                if (method.Name.Lexeme == "init" && !method.IsStatic)
                    Error(
                        method.Name,
                        "A data class's init is made from its fields; it can't have one of its own."
                    );
                else if (method.IsSetter && !method.IsStatic)
                    Error(method.Name, "A data class can't have setters: its fields can't change.");
            }

            foreach (FieldStmt field in fields)
                Error(
                    field.Name,
                    "A data class's fields go in the brackets after its name, as data class Line(product, qty)."
                );

            methods.Insert(0, dataInit);
        }

        return new ClassStmt(name, superclass, methods)
        {
            Span = SpanFrom(name),
            DataKeyword = data,
            DataFields = dataInit?.DataFields ?? [],
            WithKeyword = withKeyword,
            Traits = traits,
            Fields = fields,
            FieldInitializer =
                fields.Count == 0
                    ? null
                    : new FunctionStmt(
                        name with
                        {
                            Lexeme = $"{name.Lexeme} (fields)",
                        },
                        [],
                        [.. fields]
                    )
                    {
                        // Only the class's name, so the scope it gets never holds the caret.
                        Span = SourceSpan.From(name, name),
                    },
        };
    }

    /// <summary>
    /// "(product, qty: number, price = 0)" after a data class's name: an 'init' with those
    /// parameters, whose body sets each one on 'self', so arity, defaults and hints work as for
    /// any init. "...rest" isn't allowed.
    /// </summary>
    private FunctionStmt DataInitializer(Token name)
    {
        Token open = Consume(
            TokenType.LEFT_PAREN,
            "Expect '(' and the fields after a data class's name, as data class Line(product, qty)."
        );
        (
            List<Token> parameters,
            List<ParameterDefault?> defaults,
            bool hasRest,
            List<TypeHint?> hints,
            List<Stmt> unpacking
        ) = Parameters();
        if (unpacking.Count > 0)
            Error(
                ((LetPatternStmt)unpacking[0]).Keyword,
                "A data class's fields are names: it can't unpack a value into them."
            );
        if (hasRest)
            Error(parameters[^1], "A data class's field can't be a '...' parameter.");

        // The written names are the fields (what tooling finds at them); init's parameters are
        // copies, each set on the new instance by a field statement, as a class body's fields are.
        HashSet<string> seen = [];
        List<Token> copies = [];
        List<Stmt> body = [];
        foreach (Token field in parameters)
        {
            if (!seen.Add(field.Lexeme))
                Error(field, $"The data class already has a field '{field.Lexeme}'.");
            Token copy = field with { };
            copies.Add(copy);
            body.Add(new FieldStmt(copy, new VariableExpr(copy)));
        }

        return new FunctionStmt(
            name with
            {
                Type = TokenType.IDENTIFIER,
                Lexeme = "init",
            },
            copies,
            body,
            defaults
        )
        {
            Span = SourceSpan.From(open, Previous()),
            ParameterHints = hints,
            DataFields = parameters,
        };
    }

    /// <summary>"name = value" or "name: hint" in a class body, where a method would be "name(" and a getter "name {".</summary>
    private bool IsFieldAhead() =>
        Check(TokenType.IDENTIFIER) && PeekAt(1).Type is TokenType.EQUAL or TokenType.COLON;

    /// <summary>"name: hint = value" in a class body: the hint, the value or both.</summary>
    private FieldStmt Field()
    {
        Token name = Advance();
        TypeHint? hint = Match(TokenType.COLON) ? Hint() : null;
        Expr? value = Match(TokenType.EQUAL) ? Expression() : null;
        ConsumeSemicolon("Expect ';' after the field.");
        return Stamped(
            new FieldStmt(name, value)
            {
                Hint = hint,
                Line = name.Line,
                File = name.File,
            }
        );
    }

    /// <summary>'trait' is a plain identifier: it starts a trait only before a name and '{'.</summary>
    private bool IsTraitAhead() =>
        Check(TokenType.IDENTIFIER)
        && Peek().Lexeme == "trait"
        && PeekAt(1).Type == TokenType.IDENTIFIER
        && PeekAt(2).Type == TokenType.LEFT_BRACE;

    /// <summary>"trait Name { ... }", after the 'trait': required methods, default methods and default getters.</summary>
    private Stmt TraitDeclaration(Token keyword)
    {
        Token name = Advance();
        Token open = Advance();
        List<FunctionStmt> methods = [];
        while (!Check(TokenType.RIGHT_BRACE) && !IsAtEnd() && !EndsUnclosedBlock(open))
        {
            int start = current;
            try
            {
                methods.Add(TraitMember());
            }
            catch (ParseError)
            {
                SynchronizeClassBody();
            }

            if (current == start)
                Advance();
        }

        CloseBrace(open, "trait");
        return new TraitStmt(keyword, name, methods) { Span = SpanFrom(keyword) };
    }

    /// <summary>
    /// A trait's member: "name(params)" alone is required, "name(params) { ... }" a default
    /// method and "name { ... }" a default getter.
    /// </summary>
    private FunctionStmt TraitMember()
    {
        if (Check(TokenType.FUN))
        {
            Error(Peek(), "Methods don't start with 'fun'.");
            Advance();
        }

        if (Check(TokenType.STATIC))
            throw Error(
                Peek(),
                "A trait can't have static methods; it gives methods to instances."
            );
        if (
            Check(TokenType.IDENTIFIER)
            && Peek().Lexeme == "set"
            && PeekAt(1).Type == TokenType.IDENTIFIER
        )
            throw Error(Peek(), "A trait can't have setters.");
        if (Check(TokenType.IDENTIFIER) && PeekAt(1).Type is TokenType.EQUAL or TokenType.COLON)
            throw Error(Peek(), "A trait can't have fields; it gives a class methods.");

        if (Check(TokenType.IDENTIFIER) && PeekAt(1).Type == TokenType.LEFT_BRACE)
            return Method(false);

        Token name = Consume(TokenType.IDENTIFIER, "Expect a method name in the trait.");
        Consume(TokenType.LEFT_PAREN, "Expect '(' after the method name.");
        (
            List<Token> parameters,
            List<ParameterDefault?> defaults,
            bool hasRest,
            List<TypeHint?> hints,
            List<Stmt> unpacking
        ) = Parameters();
        TypeHint? returns = Match(TokenType.COLON) ? Hint() : null;

        if (Check(TokenType.LEFT_BRACE))
        {
            List<Stmt> body = [.. unpacking, .. Block(Advance())];
            return new FunctionStmt(name, parameters, body, defaults)
            {
                Span = SpanFrom(name),
                HasRest = hasRest,
                ParameterHints = hints,
                ReturnHint = returns,
            };
        }

        if (name.Lexeme == "init")
            Error(name, "A trait can't require init; a class makes its own instances.");
        ConsumeSemicolon("Expect a new line or ';' after a required method.");
        return new FunctionStmt(name, parameters, [], defaults)
        {
            Span = SpanFrom(name),
            HasRest = hasRest,
            ParameterHints = hints,
            ReturnHint = returns,
            IsRequired = true,
        };
    }

    /// <summary>"with Comparable, shapes.Named" in a class header: the traits it takes.</summary>
    private (Token? Keyword, List<Expr> Traits) TraitList()
    {
        if (
            !(
                Check(TokenType.IDENTIFIER)
                && Peek().Lexeme == "with"
                && PeekAt(1).Type == TokenType.IDENTIFIER
            )
        )
            return (null, []);

        Token keyword = Advance();
        List<Expr> traits = [];
        do
        {
            Expr trait = new VariableExpr(Consume(TokenType.IDENTIFIER, "Expect a trait's name."));
            while (Match(TokenType.DOT))
                trait = new GetExpr(
                    trait,
                    Consume(TokenType.IDENTIFIER, "Expect a trait's name after '.'.")
                );
            traits.Add(trait);
        } while (Match(TokenType.COMMA));

        return (keyword, traits);
    }

    /// <summary>'data' is a plain identifier: it starts a data class only before 'class'.</summary>
    private bool IsDataClassAhead() =>
        Check(TokenType.IDENTIFIER) && Peek().Lexeme == "data" && PeekAt(1).Type == TokenType.CLASS;

    /// <summary>
    /// 'enum' is a plain identifier: it starts an enum only before a name and '{', so a variable
    /// or function called 'enum' keeps working.
    /// </summary>
    private bool IsEnumAhead() =>
        Check(TokenType.IDENTIFIER)
        && Peek().Lexeme == "enum"
        && PeekAt(1).Type == TokenType.IDENTIFIER
        && PeekAt(2).Type == TokenType.LEFT_BRACE;

    /// <summary>
    /// 'enum Name { A, B = 5, C }', after the 'enum': members separated by commas or line breaks,
    /// a trailing comma allowed. A member without a value is one more than the one before, the
    /// first 0.
    /// </summary>
    private Stmt EnumDeclaration(Token keyword)
    {
        Token name = Advance();
        Token open = Advance();
        List<EnumMemberNode> members = [];
        long next = 0;
        while (!Check(TokenType.RIGHT_BRACE) && !IsAtEnd() && !EndsUnclosedBlock(open))
        {
            if (!Check(TokenType.IDENTIFIER))
            {
                Error(Peek(), "Expect a member name in the enum.");
                SkipEnumMember();
                continue;
            }

            Token member = Advance();
            long value = next;
            Token? valueToken = null;
            if (Match(TokenType.EQUAL))
            {
                Token? minus = Match(TokenType.MINUS) ? Previous() : null;
                if (
                    Check(TokenType.NUMBER)
                    && Peek().Literal is { IsWhole: true } number
                    && number.AsDecimal() is { } whole
                    && whole >= long.MinValue
                    && whole <= long.MaxValue
                )
                {
                    valueToken = Advance();
                    value = minus == null ? (long)whole : -(long)whole;
                }
                else
                {
                    Error(Peek(), "Expect a whole number for the enum member's value.");
                    SkipEnumMember();
                    continue;
                }
            }

            if (members.Exists(m => m.Name.Lexeme == member.Lexeme))
                Error(member, $"The enum already has a member '{member.Lexeme}'.");
            else if (member.Lexeme is "values" or "parse")
                Error(
                    member,
                    $"An enum member can't be called '{member.Lexeme}': {name.Lexeme}.{member.Lexeme}() is the enum's own."
                );
            else
                members.Add(new EnumMemberNode(member, value, valueToken));

            next = value == long.MaxValue ? value : value + 1;

            // A comma, a line break or the closing '}' ends a member.
            if (
                !Match(TokenType.COMMA)
                && !Check(TokenType.RIGHT_BRACE)
                && !IsAtEnd()
                && Peek().Line == Previous().Line
            )
            {
                Error(Peek(), "Expect ',' or a new line between enum members.");
                SkipEnumMember();
            }
        }

        CloseBrace(open, "enum");
        return new EnumStmt(keyword, name, members) { Span = SpanFrom(keyword) };
    }

    /// <summary>After a mistake in an enum, skips to the next member: past a ',', or to a new line or the '}'.</summary>
    private void SkipEnumMember()
    {
        int line = Peek().Line;
        while (!Check(TokenType.RIGHT_BRACE) && !IsAtEnd())
        {
            if (Match(TokenType.COMMA))
                return;
            Advance();
            if (Peek().Line != line)
                return;
        }
    }

    /// <summary>A method, 'name(params) { ... }', a getter, 'name { ... }', or a setter, 'set name(value) { ... }'.</summary>
    private FunctionStmt Method(bool isStatic)
    {
        // 'set' is a plain identifier: it starts a setter only before a name and '(', so a
        // method called 'set(key, value)' is still a method.
        if (
            Check(TokenType.IDENTIFIER)
            && Peek().Lexeme == "set"
            && PeekAt(1).Type == TokenType.IDENTIFIER
            && PeekAt(2).Type == TokenType.LEFT_PAREN
        )
            return Setter(Advance(), isStatic);

        if (Check(TokenType.IDENTIFIER) && PeekAt(1).Type == TokenType.LEFT_BRACE)
        {
            Token name = Advance();
            List<Stmt> body = Block(Advance());
            return new FunctionStmt(name, [], body)
            {
                Span = SpanFrom(name),
                IsStatic = isStatic,
                IsGetter = true,
            };
        }

        FunctionStmt method = Function("method");
        return isStatic
            ? new FunctionStmt(method.Name, method.Parameters, method.Body, method.Defaults)
            {
                Span = method.Span,
                IsStatic = true,
                HasRest = method.HasRest,
                ParameterHints = method.ParameterHints,
                ReturnHint = method.ReturnHint,
            }
            : method;
    }

    /// <summary>'set name(value) { ... }': exactly one parameter, with no default and not '...rest'.</summary>
    private FunctionStmt Setter(Token keyword, bool isStatic)
    {
        FunctionStmt setter = Function("setter");
        if (setter.Parameters.Count != 1)
            Error(setter.Name, "A setter takes exactly one parameter, the value assigned.");
        else if (setter.HasRest || setter.Defaults[0] != null)
            Error(
                setter.Parameters[0],
                "A setter's parameter can't have a default or be '...rest'."
            );

        return new FunctionStmt(setter.Name, setter.Parameters, setter.Body, setter.Defaults)
        {
            Span = setter.Span,
            IsStatic = isStatic,
            HasRest = setter.HasRest,
            SetKeyword = keyword,
            ParameterHints = setter.ParameterHints,
            ReturnHint = setter.ReturnHint,
        };
    }

    private FunctionStmt Function(string kind)
    {
        Token name = Consume(TokenType.IDENTIFIER, $"Expect {kind} name.");
        Consume(TokenType.LEFT_PAREN, $"Expect '(' after {kind} name.");
        (
            List<Token> parameters,
            List<ParameterDefault?> defaults,
            bool hasRest,
            List<TypeHint?> hints,
            List<Stmt> unpacking
        ) = Parameters();
        TypeHint? returns = Match(TokenType.COLON) ? Hint() : null;

        if (!Check(TokenType.LEFT_BRACE))
        {
            // A header still being written: keep the name and parameters, with no body.
            Error(Peek(), $"Expect '{{' before {kind} body.");
            return new FunctionStmt(name, parameters, [], defaults)
            {
                Span = SpanFrom(name),
                HasRest = hasRest,
                ParameterHints = hints,
                ReturnHint = returns,
            };
        }

        List<Stmt> body = [.. unpacking, .. Block(Advance())];
        return new FunctionStmt(name, parameters, body, defaults)
        {
            Span = SpanFrom(name),
            HasRest = hasRest,
            ParameterHints = hints,
            ReturnHint = returns,
        };
    }

    /// <summary>
    /// Parameter names, each one's default value if it has one ("name = value"), whether the
    /// last is "...name", which collects the remaining arguments, and each one's type hint ("name: number").
    /// </summary>
    /// <remarks>
    /// A pattern, "{ width, height }" or "[x, y]", is a parameter named by its own text, which no
    /// variable can be called, and a statement for the start of the body that unpacks it, so
    /// nothing after the parser needs to know about them.
    /// </remarks>
    private (
        List<Token> Names,
        List<ParameterDefault?> Defaults,
        bool HasRest,
        List<TypeHint?> Hints,
        List<Stmt> Unpacking
    ) Parameters()
    {
        List<Token> parameters = [];
        List<ParameterDefault?> defaults = [];
        List<TypeHint?> hints = [];
        List<Stmt> unpacking = [];
        bool hasRest = false;
        if (!Check(TokenType.RIGHT_PAREN))
        {
            do
            {
                if (parameters.Count >= MaxParameters)
                    Error(Peek(), $"Can't have more than {MaxParameters} parameters.");

                if (hasRest)
                    Error(Previous(), "The '...' parameter must be the last.");

                if (Match(TokenType.ELLIPSIS))
                {
                    hasRest = true;
                    Token rest = Consume(
                        TokenType.IDENTIFIER,
                        "Expect a parameter name after '...'."
                    );
                    parameters.Add(rest);
                    defaults.Add(null);
                    hints.Add(Match(TokenType.COLON) ? Hint() : null);
                    if (Check(TokenType.EQUAL))
                        Error(
                            Peek(),
                            "A '...' parameter can't have a default value: it is an empty list when nothing is left."
                        );
                    continue;
                }

                Token name;
                if (IsUnpackedParameterAhead())
                {
                    name = UnpackedParameter(unpacking);
                }
                else if (Check(TokenType.IDENTIFIER))
                {
                    name = Advance();
                }
                else
                {
                    Error(
                        Peek(),
                        Scanner.Keywords.Contains(Peek().Lexeme)
                            ? $"'{Peek().Lexeme}' is a keyword, so it can't name a parameter."
                            : "Expect parameter name."
                    );
                    break;
                }

                parameters.Add(name);
                hints.Add(Match(TokenType.COLON) ? Hint() : null);

                if (Match(TokenType.EQUAL))
                {
                    int from = current;
                    Expr value = Nested(Expression);
                    defaults.Add(new ParameterDefault(value, TextOf(from, current)));
                }
                else
                {
                    if (defaults.Any(d => d != null))
                        Error(
                            name,
                            "A parameter without a default value can't follow one with a default."
                        );
                    defaults.Add(null);
                }
            } while (Match(TokenType.COMMA) && !Check(TokenType.RIGHT_PAREN));
        }

        ConsumeClosing(TokenType.RIGHT_PAREN, "Expect ')' after parameters.", beforeBody: true);
        return (parameters, defaults, hasRest, hints, unpacking);
    }

    /// <summary>
    /// Whether a pattern comes next in a parameter list. A '{' must close with what can follow a
    /// parameter after it: in "area( {", still being written, it starts the body.
    /// </summary>
    private bool IsUnpackedParameterAhead()
    {
        if (!Check(TokenType.LEFT_BRACE))
            return Check(TokenType.LEFT_SQUARE);

        int depth = 0;
        for (int i = current; tokens[i].Type != TokenType.EOF; i++)
        {
            if (tokens[i].Type == TokenType.LEFT_BRACE)
                depth++;
            else if (tokens[i].Type == TokenType.RIGHT_BRACE && --depth == 0)
                return tokens[i + 1].Type
                    is TokenType.COMMA
                        or TokenType.RIGHT_PAREN
                        or TokenType.COLON
                        or TokenType.EQUAL;
        }

        return false;
    }

    /// <summary>"{ width, height }" or "[x, y]" as a parameter: its name, and the statement that unpacks it.</summary>
    private Token UnpackedParameter(List<Stmt> unpacking)
    {
        int from = current;
        Token open = Peek();
        Pattern pattern = Nested(Pattern);
        Token name = open with
        {
            Type = TokenType.IDENTIFIER,
            Lexeme = TextOf(from, current).Replace(" :", ":"),
        };
        // No line of its own, so the debugger doesn't stop on it before the body.
        unpacking.Add(new LetPatternStmt(open, pattern, new VariableExpr(name)));
        return name;
    }

    /// <summary>A type after ':': one type, or several separated by '|', as "number | string | nil".</summary>
    private TypeHint Hint()
    {
        int from = current;
        TypeHint first = HintPart();
        if (!Check(TokenType.BAR))
            return first;

        List<TypeHint> options = [first];
        while (Match(TokenType.BAR))
            options.Add(HintPart());
        return new TypeHint(first.Type, string.Join(" | ", options.Select(o => o.Text)))
        {
            Options = options,
        };
    }

    private TypeHint HintPart()
    {
        int from = current;
        if (Match(TokenType.NIL))
            return new TypeHint(new LiteralExpr(SmoltObject.Nil), "nil");

        Token name = Consume(
            TokenType.IDENTIFIER,
            "Expect a type after ':', such as number, string or a class name."
        );
        Expr type = new VariableExpr(name);
        while (Match(TokenType.DOT))
            type = new GetExpr(
                type,
                Consume(TokenType.IDENTIFIER, "Expect a class name after '.' in a type.")
            );

        string baseText = TextOf(from, current);
        if (baseText == "function" && Match(TokenType.LEFT_PAREN))
            return FunctionHint(type);
        if (!Match(TokenType.LESS))
            return new TypeHint(type, baseText);

        // "list<Order>", "map<string, number>": the types of the items, or of the keys and values.
        List<TypeHint> arguments = [Hint()];
        while (Match(TokenType.COMMA))
            arguments.Add(Hint());
        int expected = TypeHint.ArgumentCount(baseText);
        if (arguments.Count != expected)
            Error(
                name,
                expected == 0
                    ? $"'{baseText}' takes no types in '<>': only list, set, map and generator do."
                    : $"'{baseText}' takes {expected} type{(expected == 1 ? "" : "s")} in '<>'."
            );
        CloseAngle();
        return new TypeHint(type, $"{baseText}<{string.Join(", ", arguments.Select(a => a.Text))}>")
        {
            BaseText = baseText,
            Arguments = arguments,
        };
    }

    /// <summary>"function(Order, number): string", after its '(': what the function takes, then perhaps what it gives.</summary>
    private TypeHint FunctionHint(Expr type)
    {
        List<TypeHint> inputs = [];
        if (!Check(TokenType.RIGHT_PAREN))
        {
            do
            {
                inputs.Add(Hint());
            } while (Match(TokenType.COMMA) && !Check(TokenType.RIGHT_PAREN));
        }

        ConsumeClosing(TokenType.RIGHT_PAREN, "Expect ')' after the types a function takes.");
        TypeHint? result = Match(TokenType.COLON) ? Hint() : null;
        string text =
            $"function({string.Join(", ", inputs.Select(i => i.Text))})"
            + (result == null ? "" : $": {result.Text}");
        return new TypeHint(type, text)
        {
            BaseText = "function",
            Inputs = inputs,
            Result = result,
        };
    }

    /// <summary>
    /// The '&gt;' ending a hint's types. In "list&lt;list&lt;number&gt;&gt;" the scanner reads "&gt;&gt;" as one
    /// token: the inner list takes its first half and the outer one the token.
    /// </summary>
    private void CloseAngle()
    {
        if (splitAngle && Check(TokenType.GREATER_GREATER))
        {
            splitAngle = false;
            Advance();
            return;
        }

        if (Check(TokenType.GREATER_GREATER))
        {
            splitAngle = true;
            return;
        }

        Consume(TokenType.GREATER, "Expect '>' after the types in a hint.");
    }

    // A ">>" whose first half closed an inner hint's types; the outer one takes the token.
    private bool splitAngle;

    /// <summary>Source text for the tokens from one index up to another, spaced the usual way.</summary>
    private string TextOf(int from, int to)
    {
        System.Text.StringBuilder text = new();
        for (int i = from; i < to; i++)
        {
            Token token = tokens[i];
            if (i > from && SpaceBetween(tokens[i - 1], token, i - 1 > from ? tokens[i - 2] : null))
                text.Append(' ');
            text.Append(token.Lexeme);
        }

        return text.ToString();
    }

    private static bool SpaceBetween(Token previous, Token next, Token? beforePrevious)
    {
        if (
            next.Type
            is TokenType.COMMA
                or TokenType.RIGHT_PAREN
                or TokenType.RIGHT_SQUARE
                or TokenType.DOT
        )
            return false;
        if (
            previous.Type
            is TokenType.LEFT_PAREN
                or TokenType.LEFT_SQUARE
                or TokenType.DOT
                or TokenType.INTERPOLATION
        )
            return false;
        if (next.Type == TokenType.STRING && next.Lexeme.StartsWith('}'))
            return false;
        if (
            next.Type is TokenType.LEFT_PAREN or TokenType.LEFT_SQUARE
            && previous.Type
                is TokenType.IDENTIFIER
                    or TokenType.RIGHT_PAREN
                    or TokenType.RIGHT_SQUARE
        )
            return false;

        // A minus sign before a number, rather than a subtraction.
        bool negation =
            previous.Type == TokenType.MINUS
            && (
                beforePrevious == null
                || beforePrevious.Type
                    is TokenType.LEFT_PAREN
                        or TokenType.LEFT_SQUARE
                        or TokenType.COMMA
                        or TokenType.EQUAL
            );
        return !negation;
    }

    private Stmt VarDeclaration()
    {
        bool isConst = Previous().Lexeme == "const";
        Token name = Consume(TokenType.IDENTIFIER, "Expect variable name.");
        TypeHint? hint = Match(TokenType.COLON) ? Hint() : null;

        Expr? initializer = null;
        if (Match(TokenType.EQUAL))
            initializer = Expression();
        else if (isConst)
            Error(name, "A constant needs a value: const name = value.");

        ConsumeSemicolon("Expect ';' after variable declaration.");

        return new VarStmt(name, initializer) { Hint = hint, IsConst = isConst };
    }

    /// <summary>"let [a, b] = value;" or "let { a, b } = value;", after the 'let'.</summary>
    /// <summary>"Pair(k, v)" (or "m.Pair(k, v)") a number of tokens ahead: a data class's fields pattern after 'let'.</summary>
    private bool IsFieldsPatternAhead(int offset)
    {
        int at = offset;
        if (PeekAt(at).Type != TokenType.IDENTIFIER)
            return false;
        while (PeekAt(at + 1).Type == TokenType.DOT && PeekAt(at + 2).Type == TokenType.IDENTIFIER)
            at += 2;
        return PeekAt(at + 1).Type == TokenType.LEFT_PAREN;
    }

    private Stmt LetPattern()
    {
        Token keyword = Previous();
        Pattern pattern = Pattern();
        Consume(TokenType.EQUAL, "Expect '=' after the names to unpack into.");
        Expr initializer = Expression();
        ConsumeSemicolon("Expect ';' after variable declaration.");
        return new LetPatternStmt(keyword, pattern, initializer);
    }

    /// <summary>A statement, with the line it starts on recorded for the debugger.</summary>
    private Stmt Statement()
    {
        Token start = Peek();
        Stmt stmt = StatementAt();
        if (stmt.Line == 0)
        {
            stmt.Line = start.Line;
            stmt.File = start.File;
        }

        return Stamped(stmt);
    }

    private T Stamped<T>(T stmt)
        where T : Stmt?
    {
        if (stmt is { Line: > 0 } and not BlockStmt)
            statementLines.Add(stmt.Line);
        return stmt;
    }

    private Stmt StatementAt()
    {
        // "outer: for (...)" or "outer: while (...)": a loop that break and continue can name.
        if (
            Check(TokenType.IDENTIFIER)
            && PeekAt(1).Type == TokenType.COLON
            && PeekAt(2).Type is TokenType.FOR or TokenType.WHILE
        )
            return LabelledLoop();
        if (IsMapDestructureAhead())
            return MapDestructureStatement();
        if (Match(TokenType.FOR))
            return ForStatement();
        if (Match(TokenType.IF))
            return IfStatement();
        if (Match(TokenType.WHILE))
            return WhileStatement();
        if (IsOldFormPrint())
            return OldFormPrintStatement();
        if (Match(TokenType.RETURN))
            return ReturnStatement();
        if (Match(TokenType.BREAK))
            return BreakStatement();
        if (Match(TokenType.CONTINUE))
            return ContinueStatement();
        if (Match(TokenType.THROW))
            return ThrowStatement();
        if (Match(TokenType.YIELD))
            return YieldStatement();
        if (Match(TokenType.TRY))
            return TryStatement();
        if (Match(TokenType.MATCH))
            return MatchStatement();
        if (IsUsingAhead())
            return UsingStatement(Advance());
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
        Token? label = LoopLabel(keyword);
        ConsumeSemicolon("Expect ';' after 'break'.");

        return new BreakStmt(keyword) { Label = label };
    }

    private Stmt ContinueStatement()
    {
        Token keyword = Previous();
        Token? label = LoopLabel(keyword);
        ConsumeSemicolon("Expect ';' after 'continue'.");

        return new ContinueStmt(keyword) { Label = label };
    }

    /// <summary>The label after 'break' or 'continue' on its line, as in "break outer"; null when there's none.</summary>
    private Token? LoopLabel(Token keyword) =>
        Check(TokenType.IDENTIFIER) && Peek().Line == keyword.Line ? Advance() : null;

    /// <summary>"outer: for (...)": the label, then the loop, which keeps it.</summary>
    private Stmt LabelledLoop()
    {
        Token label = Advance();
        Advance();
        Stmt loop = StatementAt();
        switch (loop)
        {
            case ForStatement forStatement:
                forStatement.Label = label;
                break;
            case ForInStmt forIn:
                forIn.Label = label;
                break;
            case WhileStmt whileStatement:
                whileStatement.Label = label;
                break;
        }

        return loop;
    }

    /// <summary>"yield value", "yield ...items" or a bare "yield" (nil), after the 'yield'.</summary>
    private Stmt YieldStatement()
    {
        Token keyword = Previous();
        Expr? value = null;
        bool spread = false;

        // As with return, a value must start on the same line.
        if (
            !Check(TokenType.SEMICOLON)
            && !Check(TokenType.RIGHT_BRACE)
            && !IsAtEnd()
            && Peek().Line == keyword.Line
        )
        {
            spread = Match(TokenType.ELLIPSIS);
            value = Expression();
        }

        ConsumeSemicolon("Expect ';' after the value to yield.");
        return new YieldStmt(keyword, value, spread);
    }

    private Stmt ThrowStatement()
    {
        Token keyword = Previous();
        Expr value = Expression();
        ConsumeSemicolon("Expect ';' after the value to throw.");
        return new ThrowStmt(keyword, value);
    }

    /// <summary>
    /// "try { ... } catch (name: Type if guard) { ... } finally { ... }", after the 'try': any
    /// number of catches, each with an optional "(name)", type and guard, then an optional finally.
    /// </summary>
    private Stmt TryStatement()
    {
        Token keyword = Previous();
        BlockStmt body = BlockStatement("try");

        if (!Check(TokenType.CATCH) && !Check(TokenType.FINALLY))
            throw Error(Peek(), "Expect 'catch' or 'finally' after the try block.");

        List<CatchClause> catches = [];
        while (Match(TokenType.CATCH))
        {
            Token catchKeyword = Previous();
            if (catches.Count > 0 && catches[^1].TakesAll)
                Error(
                    catchKeyword,
                    "The catch before this one takes every error, so this one would never run."
                );

            Token? name = null;
            TypeHint? type = null;
            Expr? guard = null;
            if (Match(TokenType.LEFT_PAREN))
            {
                name = Consume(TokenType.IDENTIFIER, "Expect a name for the error.");
                if (Match(TokenType.COLON))
                    type = Hint();
                if (Match(TokenType.IF))
                    guard = Nested(Expression);
                ConsumeClosing(
                    TokenType.RIGHT_PAREN,
                    "Expect ')' after the error's name.",
                    beforeBody: true
                );
            }

            catches.Add(new CatchClause(catchKeyword, name, type, guard, BlockStatement("catch")));
        }

        BlockStmt? finallyBody = Match(TokenType.FINALLY) ? BlockStatement("finally") : null;
        return new TryStmt(keyword, body, catches, finallyBody);
    }

    /// <summary>
    /// "using (let" starts a using statement. 'using' is matched by its lexeme, so it isn't a
    /// reserved word: no call can have 'let' as its first argument.
    /// </summary>
    private bool IsUsingAhead() =>
        Peek() is { Type: TokenType.IDENTIFIER, Lexeme: "using" }
        && PeekAt(1).Type == TokenType.LEFT_PAREN
        && PeekAt(2).Type == TokenType.VAR;

    /// <summary>
    /// "using (let name = value) { ... }", after the 'using': a block holding the variable and a
    /// <see cref="UsingStmt"/>, so the name is a local of that block.
    /// </summary>
    private Stmt UsingStatement(Token keyword)
    {
        Consume(TokenType.LEFT_PAREN, "Expect '(' after 'using'.");
        Token let = Advance();
        Token name = Consume(TokenType.IDENTIFIER, "Expect a name for the value to dispose.");
        TypeHint? hint = Match(TokenType.COLON) ? Hint() : null;
        Consume(TokenType.EQUAL, "Expect '=' and a value: using (let name = value) { ... }.");
        Expr initializer = Nested(Expression);
        ConsumeClosing(TokenType.RIGHT_PAREN, "Expect ')' after the value.", beforeBody: true);

        VarStmt variable = new(name, initializer)
        {
            Hint = hint,
            IsConst = let.Lexeme == "const",
            Line = keyword.Line,
            File = keyword.File,
        };
        BlockStmt body = BlockStatement("using (...)");
        return new BlockStmt([Stamped(variable), new UsingStmt(keyword, variable, body)])
        {
            Span = SpanFrom(keyword),
        };
    }

    private BlockStmt BlockStatement(string after)
    {
        Token open = Consume(TokenType.LEFT_BRACE, $"Expect '{{' after '{after}'.");
        return new BlockStmt(Block(open)) { Span = SpanFrom(open) };
    }

    /// <summary>"match (value) { pattern (if guard)? => statement ... }", after the 'match'.</summary>
    private Stmt MatchStatement()
    {
        Token keyword = Previous();
        Consume(TokenType.LEFT_PAREN, "Expect '(' after 'match'.");
        Expr subject = Nested(Expression);
        ConsumeClosing(
            TokenType.RIGHT_PAREN,
            "Expect ')' after the value to match.",
            beforeBody: true
        );
        Token open = Consume(TokenType.LEFT_BRACE, "Expect '{' before the match arms.");

        List<MatchArm> arms = [];
        while (!Check(TokenType.RIGHT_BRACE) && !IsAtEnd() && !EndsUnclosedBlock(open))
        {
            int start = current;
            try
            {
                Token first = Peek();
                Pattern pattern = Pattern();
                Expr? guard = Match(TokenType.IF) ? Guard() : null;
                Consume(TokenType.ARROW, "Expect '=>' after the pattern.");
                Stmt body = Statement();
                arms.Add(new MatchArm(pattern, guard, body) { Span = SpanFrom(first) });
            }
            catch (ParseError)
            {
                Synchronize();
            }

            if (current == start)
                Advance();
        }

        CloseBrace(open, "match");
        return new MatchStmt(keyword, subject, arms) { Span = SpanFrom(keyword) };
    }

    /// <summary>
    /// "match (value) { pattern (if guard)? => value ... }", after the 'match', where a value is
    /// expected. Each arm ends at a ',' or the end of its line.
    /// </summary>
    private Expr MatchExpression()
    {
        Token keyword = Previous();
        Consume(TokenType.LEFT_PAREN, "Expect '(' after 'match'.");
        Expr subject = Nested(Expression);
        ConsumeClosing(
            TokenType.RIGHT_PAREN,
            "Expect ')' after the value to match.",
            beforeBody: true
        );
        Token open = Consume(TokenType.LEFT_BRACE, "Expect '{' before the match arms.");

        List<MatchArm> arms = [];

        // Arms end at line breaks, as statements do, even when the match is inside brackets.
        int outer = nesting;
        int outerGuard = guardNesting;
        nesting = 0;
        guardNesting = -1;
        try
        {
            while (!Check(TokenType.RIGHT_BRACE) && !IsAtEnd() && !EndsUnclosedBlock(open))
            {
                int start = current;
                try
                {
                    Token first = Peek();
                    Pattern pattern = Pattern();
                    Expr? guard = Match(TokenType.IF) ? Guard() : null;
                    Consume(TokenType.ARROW, "Expect '=>' after the pattern.");
                    Expr value = Expression();
                    arms.Add(new MatchArm(pattern, guard, null, value) { Span = SpanFrom(first) });

                    if (
                        !Match(TokenType.COMMA)
                        && !Check(TokenType.RIGHT_BRACE)
                        && !IsAtEnd()
                        && !OnNewLine()
                    )
                        throw Error(Peek(), "Expect ',' or a new line after the match arm.");
                }
                catch (ParseError)
                {
                    Synchronize();
                }

                if (current == start)
                    Advance();
            }
        }
        finally
        {
            nesting = outer;
            guardNesting = outerGuard;
        }

        CloseBrace(open, "match");
        if (arms.Count == 0)
            Error(keyword, "A match used as a value needs at least one arm.");

        return new MatchExpr(keyword, subject, arms) { Span = SpanFrom(keyword) };
    }

    /// <summary>A pattern, as in a match arm, a for-in loop or "let [a, b] = ...".</summary>
    private Pattern Pattern()
    {
        Pattern first = OnePattern();
        if (!Check(TokenType.BAR))
            return first;

        List<Pattern> alternatives = [first];
        while (Match(TokenType.BAR))
            alternatives.Add(OnePattern());
        if (alternatives.Select(BoundName).FirstOrDefault(n => n != null) is { } bound)
            Error(
                bound,
                "A pattern with '|' can't bind a name, as the others wouldn't set it; to test for a type, write 'Circle _'."
            );
        return new AlternativesPattern(alternatives);
    }

    /// <summary>The first name a pattern binds, or null.</summary>
    private static Token? BoundName(Pattern pattern) =>
        pattern switch
        {
            BindingPattern binding => binding.Name,
            ListPattern list => list
                .Items.Append(list.Rest)
                .OfType<Pattern>()
                .Select(BoundName)
                .FirstOrDefault(n => n != null),
            MapPattern map => map
                .Entries.Select(e => e.Value)
                .Append(map.Rest)
                .OfType<Pattern>()
                .Select(BoundName)
                .FirstOrDefault(n => n != null),
            ClassPattern @class => (@class.Fields ?? [])
                .Append(@class.Inner)
                .Select(BoundName)
                .FirstOrDefault(n => n != null),
            DefaultPattern withDefault => BoundName(withDefault.Inner),
            _ => null,
        };

    /// <summary>
    /// Whether a comparison starting a line is the next arm's pattern, "&lt; 5 =>", rather than the
    /// line above carrying on: a literal, and perhaps alternatives, up to a '=>' or an 'if'.
    /// </summary>
    private bool IsComparisonPatternAhead()
    {
        if (
            !OnNewLine()
            || Peek().Type
                is not (
                    TokenType.LESS
                    or TokenType.LESS_EQUAL
                    or TokenType.GREATER
                    or TokenType.GREATER_EQUAL
                )
        )
            return false;

        int line = Peek().Line;
        for (int i = 1; PeekAt(i).Line == line; i++)
        {
            switch (PeekAt(i).Type)
            {
                case TokenType.ARROW or TokenType.IF:
                    return true;
                case TokenType.NUMBER
                or TokenType.STRING
                or TokenType.MINUS
                or TokenType.BAR
                or TokenType.LESS
                or TokenType.LESS_EQUAL
                or TokenType.GREATER
                or TokenType.GREATER_EQUAL
                or TokenType.NIL
                or TokenType.TRUE
                or TokenType.FALSE:
                    continue;
                default:
                    return false;
            }
        }

        return false;
    }

    private Pattern OnePattern()
    {
        if (Match(TokenType.LESS, TokenType.LESS_EQUAL, TokenType.GREATER, TokenType.GREATER_EQUAL))
        {
            Token op = Previous();
            bool negative = Match(TokenType.MINUS);
            if (!Check(TokenType.NUMBER) && (negative || !Check(TokenType.STRING)))
                throw Error(Peek(), $"Expect a number or string after '{op.Lexeme}' in a pattern.");
            SmoltObject value = Advance().Literal!.Value;
            return new ComparisonPattern(op, negative ? -value : value);
        }

        if (Match(TokenType.NUMBER, TokenType.STRING))
            return new LiteralPattern(Previous(), Previous().Literal!.Value);
        if (Match(TokenType.TRUE))
            return new LiteralPattern(Previous(), SmoltObject.True);
        if (Match(TokenType.FALSE))
            return new LiteralPattern(Previous(), SmoltObject.False);
        if (Match(TokenType.NIL))
            return new LiteralPattern(Previous(), SmoltObject.Nil);

        if (Match(TokenType.MINUS))
        {
            Token minus = Previous();
            Token number = Consume(TokenType.NUMBER, "Expect a number after '-' in a pattern.");
            return new LiteralPattern(minus, -number.Literal!.Value);
        }

        if (Match(TokenType.LEFT_SQUARE))
        {
            Token bracket = Previous();
            List<Pattern> items = [];
            Pattern? rest = null;
            if (!Check(TokenType.RIGHT_SQUARE))
            {
                do
                {
                    if (rest != null)
                        Error(Peek(), "The '...' pattern must be the last.");
                    if (Match(TokenType.ELLIPSIS))
                        rest = RestAfterDots();
                    else
                    {
                        Pattern item = WithDefault(Pattern());
                        if (item is not DefaultPattern && items.LastOrDefault() is DefaultPattern)
                            Error(
                                item.Token,
                                "An item without a default can't follow one with a default."
                            );
                        items.Add(item);
                    }
                } while (Match(TokenType.COMMA) && !Check(TokenType.RIGHT_SQUARE));
            }

            ConsumeClosing(TokenType.RIGHT_SQUARE, "Expect ']' after the list pattern.");
            return new ListPattern(bracket, items, rest);
        }

        if (Match(TokenType.LEFT_BRACE))
            return MapPatternAfterBrace();

        if (Match(TokenType.IDENTIFIER))
        {
            Token name = Previous();

            // "Line(p, 2, _)": a data class's fields, in order, then perhaps a name for the instance.
            if (Check(TokenType.LEFT_PAREN))
                return FieldsPattern(new VariableExpr(name), name);

            // "Circle c": a class, then the name for the matched instance.
            if (Match(TokenType.IDENTIFIER))
                return new ClassPattern(new VariableExpr(name), name, NameOrWildcard(Previous()));

            // "shapes.Circle c": a class from an imported module. With no name after it,
            // "Status.Shipped" is a value the subject must equal.
            if (Check(TokenType.DOT))
            {
                Expr type = new VariableExpr(name);
                Token last = name;
                while (Match(TokenType.DOT))
                {
                    last = Consume(TokenType.IDENTIFIER, "Expect a name after '.' in a pattern.");
                    type = new GetExpr(type, last);
                }

                if (Check(TokenType.LEFT_PAREN))
                    return FieldsPattern(type, last);

                if (!Check(TokenType.IDENTIFIER))
                    return new ValuePattern((GetExpr)type);

                return new ClassPattern(type, last, NameOrWildcard(Advance()));
            }

            return NameOrWildcard(name);
        }

        throw Error(Peek(), "Expect a pattern: a value, a name, '_' or a list of patterns.");
    }

    /// <summary>"Line(p, 2, _)" or "Line(p, q) line", at the '(': a pattern per field of a data class.</summary>
    private ClassPattern FieldsPattern(Expr type, Token name)
    {
        Advance();
        List<Pattern> fields = [];
        if (!Check(TokenType.RIGHT_PAREN))
        {
            do
            {
                fields.Add(Nested(Pattern));
            } while (Match(TokenType.COMMA) && !Check(TokenType.RIGHT_PAREN));
        }

        ConsumeClosing(TokenType.RIGHT_PAREN, "Expect ')' after the fields' patterns.");
        Pattern inner = Match(TokenType.IDENTIFIER)
            ? NameOrWildcard(Previous())
            : new WildcardPattern(Previous());
        return new ClassPattern(type, name, inner) { Fields = fields };
    }

    /// <summary>"{ name, email: address, "a b": c }", after the '{'.</summary>
    private Pattern MapPatternAfterBrace()
    {
        Token brace = Previous();
        List<MapPatternEntry> entries = [];
        Pattern? rest = null;
        if (!Check(TokenType.RIGHT_BRACE))
        {
            do
            {
                if (Check(TokenType.RIGHT_BRACE))
                    break;

                if (rest != null)
                    Error(Peek(), "The '...' pattern must be the last.");

                if (Match(TokenType.ELLIPSIS))
                {
                    rest = RestAfterDots();
                    continue;
                }

                if (Match(TokenType.STRING))
                {
                    Token key = Previous();
                    Consume(
                        TokenType.COLON,
                        "Expect ':' and a name after a quoted key, as in { \"a b\": name }."
                    );
                    entries.Add(
                        new MapPatternEntry(
                            key,
                            key.Literal!.Value.GetString(),
                            WithDefault(Pattern())
                        )
                    );
                    continue;
                }

                Token name = Consume(TokenType.IDENTIFIER, "Expect a key name in the map pattern.");
                entries.Add(
                    new MapPatternEntry(
                        name,
                        name.Lexeme,
                        WithDefault(Match(TokenType.COLON) ? Pattern() : new BindingPattern(name))
                    )
                );
            } while (Match(TokenType.COMMA) && !Check(TokenType.RIGHT_BRACE));
        }

        ConsumeClosing(TokenType.RIGHT_BRACE, "Expect '}' after the map pattern.");
        return new MapPattern(brace, entries, rest);
    }

    /// <summary>A pattern in a list or map pattern, with "= value" after it if there is one.</summary>
    private Pattern WithDefault(Pattern pattern) =>
        Match(TokenType.EQUAL)
            ? new DefaultPattern(pattern, Previous(), Nested(Expression))
            : pattern;

    /// <summary>The name or '_' after "..." in a list or map pattern.</summary>
    private Pattern RestAfterDots() =>
        NameOrWildcard(
            Consume(TokenType.IDENTIFIER, "Expect a name or '_' after '...' in a pattern.")
        );

    private static Pattern NameOrWildcard(Token name) =>
        name.Lexeme == "_" ? new WildcardPattern(name) : new BindingPattern(name);

    private Stmt ReturnStatement()
    {
        Token keyword = Previous();
        Expr? value = null;

        // A value must start on the same line: "return" on its own line returns nil.
        if (
            !Check(TokenType.SEMICOLON)
            && !Check(TokenType.RIGHT_BRACE)
            && !IsAtEnd()
            && Peek().Line == keyword.Line
        )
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

        bool forIn =
            Check(TokenType.VAR)
            && (
                PeekAt(1).Type is TokenType.LEFT_SQUARE or TokenType.LEFT_BRACE
                || IsFieldsPatternAhead(1)
                || PeekAt(1).Type == TokenType.IDENTIFIER
                    && PeekAt(2).Type is TokenType.IN or TokenType.COMMA
            );
        if (forIn)
            return ForInStatement(forToken);

        Stmt? initializer;
        if (Match(TokenType.SEMICOLON))
            initializer = null;
        else if (Match(TokenType.VAR))
            initializer = VarDeclaration();
        else
            initializer = ExpressionStatement();

        Expr? condition = null;
        if (!Check(TokenType.SEMICOLON))
            condition = Nested(Expression);

        Consume(TokenType.SEMICOLON, "Expect ';' after loop condition.");

        Expr? increment = null;
        if (!Check(TokenType.RIGHT_PAREN))
            increment = Nested(Expression);

        Consume(TokenType.RIGHT_PAREN, "Expect ')' after for clauses.");

        Stmt body = Statement();

        return new ForStatement(
            forToken,
            initializer,
            condition,
            increment == null ? null : new ExpressionStmt(increment),
            body
        )
        {
            Span = SpanFrom(forToken),
        };
    }

    /// <summary>"for (let pattern in collection) body", after the '('.</summary>
    private Stmt ForInStatement(Token forToken)
    {
        bool isConst = Advance().Lexeme == "const"; // let or const
        Pattern target = Pattern();
        Pattern? position = null;
        // "for (let i, x in xs)": the position (or a map's key), then the item (or its value).
        if (Match(TokenType.COMMA))
        {
            position = target;
            if (position is not (BindingPattern or WildcardPattern))
                Error(Previous(), "Expect a name before ',': the item's position, or a map's key.");
            target = Pattern();
        }
        Consume(TokenType.IN, "Expect 'in' after the loop variable.");
        Expr collection = Nested(Expression);
        ConsumeClosing(
            TokenType.RIGHT_PAREN,
            "Expect ')' after the collection to loop over.",
            beforeBody: true
        );
        Stmt body = Statement();

        return new ForInStmt(forToken, target, collection, body)
        {
            Span = SpanFrom(forToken),
            IsConst = isConst,
            Position = position,
        };
    }

    private Stmt IfStatement()
    {
        Consume(TokenType.LEFT_PAREN, "Expect '(' after 'if'.");
        Expr condition = Nested(Expression);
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
        Token keyword = Previous();
        Consume(TokenType.LEFT_PAREN, "Expect '(' after 'while'.");
        Expr condition = Nested(Expression);

        Consume(TokenType.RIGHT_PAREN, "Expect ')' after while condition.");
        Stmt body = Statement();

        return new WhileStmt(keyword, condition, body);
    }

    /// <param name="open">The block's '{', already consumed.</param>
    private List<Stmt> Block(Token open)
    {
        List<Stmt> statements = [];

        // A block inside brackets, such as a lambda passed to a call, has statements of its own.
        int outer = nesting;
        int outerGuard = guardNesting;
        nesting = 0;
        guardNesting = -1;
        try
        {
            while (!Check(TokenType.RIGHT_BRACE) && !IsAtEnd() && !EndsUnclosedBlock(open))
            {
                int start = current;
                Stmt? stmt = Declaration();
                if (current == start)
                    Advance();
                else if (stmt != null)
                    statements.Add(stmt);
            }
        }
        finally
        {
            nesting = outer;
            guardNesting = outerGuard;
        }

        CloseBrace(open, "block");
        return statements;
    }

    private T Nested<T>(Func<T> parse)
    {
        nesting++;
        try
        {
            return parse();
        }
        finally
        {
            nesting--;
        }
    }

    /// <summary>True when the next token starts a new line outside any brackets, so it could start a new statement.</summary>
    private bool OnNewLine() => nesting == 0 && current > 0 && Peek().Line > Previous().Line;

    /// <summary>Consumes the '}' closing a block, or reports the '{' that was never closed.</summary>
    private void CloseBrace(Token open, string what)
    {
        if (Check(TokenType.RIGHT_BRACE))
            Advance();
        else
            Error(open, $"Expect a matching '}}' for this {what}.");
    }

    /// <summary>
    /// Whether the statement starting here is the old form, "print x": the name print followed on
    /// its line by the start of an expression other than '(', or by a '(' whose ')' more of an
    /// expression follows on the same line, as in "print (a) + 1".
    /// </summary>
    private bool IsOldFormPrint()
    {
        Token print = Peek();
        if (print.Type != TokenType.IDENTIFIER || print.Lexeme != "print")
            return false;

        Token next = PeekAt(1);
        if (next.Type == TokenType.EOF || next.Line != print.Line)
            return false;

        if (next.Type == TokenType.LEFT_PAREN)
        {
            int close = MatchingParen(current + 1);
            if (close < 0)
                return false;

            Token after = tokens[Math.Min(close + 1, tokens.Count - 1)];
            return after.Line == tokens[close].Line && ContinuesExpression(after.Type);
        }

        // "print ++x" is the old form; "print++" on its own isn't.
        if (next.Type is TokenType.PLUS_PLUS or TokenType.MINUS_MINUS)
            return PeekAt(2) is { Type: TokenType.IDENTIFIER } operand
                && operand.Line == print.Line;

        return next.Type
            is TokenType.IDENTIFIER
                or TokenType.STRING
                or TokenType.NUMBER
                or TokenType.INTERPOLATION
                or TokenType.LEFT_SQUARE
                or TokenType.LEFT_BRACE
                or TokenType.MINUS
                or TokenType.BANG
                or TokenType.TILDE
                or TokenType.NIL
                or TokenType.TRUE
                or TokenType.FALSE
                or TokenType.THIS
                or TokenType.SUPER
                or TokenType.MATCH;
    }

    /// <summary>The index of the ')' closing the '(' at an index, or -1 when it isn't closed.</summary>
    private int MatchingParen(int open)
    {
        int depth = 0;
        for (int i = open; i < tokens.Count; i++)
        {
            switch (tokens[i].Type)
            {
                case TokenType.LEFT_PAREN or TokenType.LEFT_SQUARE or TokenType.LEFT_BRACE:
                    depth++;
                    break;
                case TokenType.RIGHT_PAREN or TokenType.RIGHT_SQUARE or TokenType.RIGHT_BRACE:
                    depth--;
                    if (depth == 0)
                        return tokens[i].Type == TokenType.RIGHT_PAREN ? i : -1;
                    if (depth < 0)
                        return -1;
                    break;
            }
        }

        return -1;
    }

    /// <summary>Tokens that carry on an expression after a ')': operators, a call, an index or a member.</summary>
    private static bool ContinuesExpression(TokenType type) =>
        type
            is TokenType.DOT
                or TokenType.QUESTION_DOT
                or TokenType.LEFT_PAREN
                or TokenType.LEFT_SQUARE
                or TokenType.PLUS
                or TokenType.MINUS
                or TokenType.STAR
                or TokenType.SLASH
                or TokenType.PERCENT
                or TokenType.STAR_STAR
                or TokenType.AMPERSAND
                or TokenType.BAR
                or TokenType.TILDE
                or TokenType.LESS_LESS
                or TokenType.GREATER_GREATER
                or TokenType.EQUAL_EQUAL
                or TokenType.BANG_EQUAL
                or TokenType.GREATER
                or TokenType.GREATER_EQUAL
                or TokenType.LESS
                or TokenType.LESS_EQUAL
                or TokenType.AND
                or TokenType.OR
                or TokenType.IN
                or TokenType.IS
                or TokenType.QUESTION
                or TokenType.QUESTION_QUESTION
                or TokenType.PIPE
                or TokenType.ARROW;

    /// <summary>
    /// "print x": an error, read as a call of print with the one value so the rest of the script
    /// still parses and the quick fix can wrap the value in parentheses.
    /// </summary>
    private Stmt OldFormPrintStatement()
    {
        Token print = Advance();
        Token first = Peek();
        Report(
            print,
            new Diagnostic(
                DiagnosticKind.Syntax,
                print.Line,
                print.Column,
                print.Lexeme.Length,
                OldFormPrint.Message,
                $" at '{print.Lexeme}'"
            )
        );

        Expr value = Expression();
        oldFormPrints.Add(new OldFormPrint(print, first, Previous()));
        ConsumeSemicolon("Expect ';' after value.");
        return new ExpressionStmt(new CallExpr(new VariableExpr(print), print, [value]));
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
        Expr expr = Conditional();

        if (
            Match(
                TokenType.PLUS_EQUAL,
                TokenType.MINUS_EQUAL,
                TokenType.STAR_EQUAL,
                TokenType.SLASH_EQUAL,
                TokenType.PERCENT_EQUAL,
                TokenType.STAR_STAR_EQUAL,
                TokenType.QUESTION_QUESTION_EQUAL,
                TokenType.AMPERSAND_EQUAL,
                TokenType.BAR_EQUAL,
                TokenType.LESS_LESS_EQUAL,
                TokenType.GREATER_GREATER_EQUAL
            )
        )
        {
            Token compound = Previous();
            Expr value = Assignment();

            if (expr is VariableExpr or GetExpr or IndexExpr or SuperExpr)
            {
                TokenType arithmetic = compound.Type switch
                {
                    TokenType.PLUS_EQUAL => TokenType.PLUS,
                    TokenType.MINUS_EQUAL => TokenType.MINUS,
                    TokenType.STAR_EQUAL => TokenType.STAR,
                    TokenType.SLASH_EQUAL => TokenType.SLASH,
                    TokenType.STAR_STAR_EQUAL => TokenType.STAR_STAR,
                    // "a ??= b" sets a to b only when a is nil.
                    TokenType.QUESTION_QUESTION_EQUAL => TokenType.QUESTION_QUESTION,
                    TokenType.AMPERSAND_EQUAL => TokenType.AMPERSAND,
                    TokenType.BAR_EQUAL => TokenType.BAR,
                    TokenType.LESS_LESS_EQUAL => TokenType.LESS_LESS,
                    TokenType.GREATER_GREATER_EQUAL => TokenType.GREATER_GREATER,
                    _ => TokenType.PERCENT,
                };
                return new CompoundAssignExpr(expr, compound with { Type = arithmetic }, value);
            }

            Error(compound, "Invalid assignment target.");
            return expr;
        }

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

            if (expr is SuperExpr super)
                return new SuperSetExpr(super, value);

            if (expr is ListExpr targets)
                return Destructure(targets, value);

            Error(equals, "Invalid assignment target.");
        }

        return expr;
    }

    /// <summary>
    /// "[a, obj.b, xs[0], [c, d], ...rest] = value": an assignment for each target, of the item
    /// at its place in the value. "_" takes an item without assigning it.
    /// </summary>
    private DestructureAssignExpr Destructure(ListExpr targets, Expr value)
    {
        List<Expr> assignments = [];
        bool hasRest = false;
        for (int i = 0; i < targets.Items.Count; i++)
        {
            Expr target = targets.Items[i];
            bool rest = false;
            if (target is SpreadExpr spread)
            {
                if (i != targets.Items.Count - 1)
                    Error(spread.Dots, "A '...' target must be the last one.");
                rest = hasRest = true;
                target = spread.Value;
            }

            DestructuredItemExpr item = new(targets.Token, i, rest);
            Expr? assignment = target switch
            {
                VariableExpr { Name.Lexeme: "_" } => null,
                VariableExpr variable => new AssignmentExpr(variable.Name, item),
                GetExpr get => new SetExpr(get.Object, get.Name, item),
                IndexExpr index => new IndexSetExpr(index.Object, index.Bracket, index.Index, item),
                ListExpr nested when !rest => Destructure(nested, item),
                _ => InvalidTarget(targets.Token),
            };
            if (assignment != null)
                assignments.Add(assignment);
        }

        return new DestructureAssignExpr(
            targets.Token,
            targets.Items.Count,
            hasRest,
            assignments,
            value
        );
    }

    /// <summary>
    /// "{ name, email: e } = user" at the start of a statement, where a '{' would start a block:
    /// names (each perhaps followed by ': target') or a "...rest", then '}' and '=' on its line,
    /// which no block can be followed by.
    /// </summary>
    private bool IsMapDestructureAhead()
    {
        if (
            !Check(TokenType.LEFT_BRACE)
            || PeekAt(1).Type is not (TokenType.IDENTIFIER or TokenType.ELLIPSIS)
            || (
                PeekAt(1).Type == TokenType.IDENTIFIER
                && PeekAt(2).Type
                    is not (TokenType.COMMA or TokenType.COLON or TokenType.RIGHT_BRACE)
            )
        )
            return false;

        int depth = 0;
        for (int i = current; tokens[i].Type != TokenType.EOF; i++)
        {
            switch (tokens[i].Type)
            {
                case TokenType.LEFT_BRACE or TokenType.LEFT_PAREN or TokenType.LEFT_SQUARE:
                    depth++;
                    break;
                case TokenType.RIGHT_BRACE or TokenType.RIGHT_PAREN or TokenType.RIGHT_SQUARE:
                    if (--depth == 0)
                        return tokens[i].Type == TokenType.RIGHT_BRACE
                            && tokens[i + 1].Type == TokenType.EQUAL
                            && tokens[i + 1].Line == tokens[i].Line;
                    break;
                case TokenType.SEMICOLON when depth == 1:
                    return false;
            }
        }

        return false;
    }

    /// <summary>
    /// "{ name, email: e, ...rest } = user": assigns each named key's value (from a map, or an
    /// instance's fields) to the name, or to the target after its ':', and the rest as a map.
    /// </summary>
    private Stmt MapDestructureStatement()
    {
        Token brace = Advance();
        List<string> keys = [];
        List<Token> renamed = [];
        List<Token> shorthand = [];
        List<Expr> assignments = [];
        bool hasRest = false;
        do
        {
            if (Check(TokenType.RIGHT_BRACE))
                break;

            if (hasRest)
                Error(Previous(), "A '...' target must be the last one.");

            Expr target;
            if (Match(TokenType.ELLIPSIS))
            {
                hasRest = true;
                target = new VariableExpr(
                    Consume(TokenType.IDENTIFIER, "Expect a name after '...'.")
                );
            }
            else
            {
                Token key = Consume(TokenType.IDENTIFIER, "Expect a key's name.");
                keys.Add(key.Lexeme);
                if (Match(TokenType.COLON))
                {
                    renamed.Add(key);
                    target = Nested(Expression);
                }
                else
                {
                    shorthand.Add(key);
                    target = new VariableExpr(key);
                }
            }

            DestructuredItemExpr item = new(brace, hasRest ? keys.Count : keys.Count - 1, false);
            Expr? assignment = target switch
            {
                VariableExpr { Name.Lexeme: "_" } => null,
                VariableExpr variable => new AssignmentExpr(variable.Name, item),
                GetExpr get => new SetExpr(get.Object, get.Name, item),
                IndexExpr index => new IndexSetExpr(index.Object, index.Bracket, index.Index, item),
                _ => InvalidTarget(brace),
            };
            if (assignment != null)
                assignments.Add(assignment);
        } while (Match(TokenType.COMMA) && !Check(TokenType.RIGHT_BRACE));

        ConsumeClosing(TokenType.RIGHT_BRACE, "Expect '}' after the keys.");
        Consume(TokenType.EQUAL, "Expect '=' after the keys.");
        Expr value = Expression();
        ConsumeSemicolon("Expect ';' after the value.");
        return new ExpressionStmt(
            new DestructureAssignExpr(
                brace,
                keys.Count + (hasRest ? 1 : 0),
                hasRest,
                assignments,
                value
            )
            {
                Keys = keys,
                RenamedKeys = renamed,
                ShorthandKeys = shorthand,
            }
        );
    }

    private Expr? InvalidTarget(Token bracket)
    {
        Error(
            bracket,
            "Each target in [...] = must be a name, a field, an index or a [...] of targets."
        );
        return null;
    }

    /// <summary>"condition ? a : b". Right-associative, so "a ? b : c ? d : e" needs no parentheses.</summary>
    private Expr Conditional()
    {
        Expr expr = Coalesce();

        if (Match(TokenType.QUESTION))
        {
            Token question = Previous();
            Expr thenValue = Expression();
            Consume(TokenType.COLON, "Expect ':' after the value used when the condition is true.");
            Expr elseValue = Conditional();
            return new ConditionalExpr(expr, question, thenValue, elseValue);
        }

        return expr;
    }

    /// <summary>"a ?? b" is a unless a is nil, when it is b (which is only evaluated then).</summary>
    private Expr Coalesce()
    {
        Expr expr = Pipe();

        while (Match(TokenType.QUESTION_QUESTION))
        {
            Token op = Previous();
            Expr right = Pipe();
            expr = new LogicalExpr(expr, op, right);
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
                {
                    Names = call.Names is { } names ? [null, .. names] : null,
                }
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
        LeftAssociative(
            Comparison,
            TokenType.BANG_EQUAL,
            TokenType.EQUAL_EQUAL,
            TokenType.IN,
            TokenType.IS
        );

    private Expr Comparison() =>
        LeftAssociative(
            BitOr,
            TokenType.GREATER,
            TokenType.GREATER_EQUAL,
            TokenType.LESS,
            TokenType.LESS_EQUAL
        );

    // The bitwise operators bind tighter than comparisons, as in Python, so "x & 1 == 1" is
    // "(x & 1) == 1"; from loose to tight: |, ~ (exclusive or), &, then << and >>.
    private Expr BitOr() => LeftAssociative(BitXor, TokenType.BAR);

    private Expr BitXor() => LeftAssociative(BitAnd, TokenType.TILDE);

    private Expr BitAnd() => LeftAssociative(Shift, TokenType.AMPERSAND);

    private Expr Shift() => LeftAssociative(Term, TokenType.LESS_LESS, TokenType.GREATER_GREATER);

    private Expr Term() => LeftAssociative(Factor, TokenType.MINUS, TokenType.PLUS);

    private Expr Factor() =>
        LeftAssociative(Unary, TokenType.SLASH, TokenType.STAR, TokenType.PERCENT);

    private Expr LeftAssociative(Func<Expr> operand, params TokenType[] operators)
    {
        Token first = Peek();
        Expr expr = operand();

        // "-" or "~" starting a line is a new statement's negation, not a subtraction.
        while (
            !((Check(TokenType.MINUS) || Check(TokenType.TILDE)) && OnNewLine())
            && !IsComparisonPatternAhead()
            && Match(operators)
        )
        {
            Token op = Previous();

            // "x is not T".
            Token? not =
                op.Type == TokenType.IS && IsNotAhead(TokenType.IDENTIFIER, TokenType.NIL)
                    ? Advance()
                    : null;
            Expr right = operand();
            expr = new BinaryExpr(expr, op, right);
            if (not != null)
                expr = Negated(not, first, true, "write !(x is T).", expr);
        }

        // "x not in xs".
        if (operators.Contains(TokenType.IN) && !OnNewLine() && IsNotAhead(TokenType.IN))
        {
            Token not = Advance();
            Token op = Advance();
            expr = new BinaryExpr(expr, op, operand());
            expr = Negated(not, first, true, "write !(x in xs).", expr);
        }

        return expr;
    }

    /// <summary>Whether the name 'not' comes next, with one of these tokens after it on its line.</summary>
    private bool IsNotAhead(params TokenType[] next) =>
        Peek() is { Type: TokenType.IDENTIFIER, Lexeme: "not" } not
        && PeekAt(1).Line == not.Line
        && next.Contains(PeekAt(1).Type);

    /// <summary>
    /// "not (a or b)": a call of a function called 'not', unless the file never declares one.
    /// </summary>
    private bool DeclaresNot() =>
        tokens
            .Skip(1)
            .Where((t, i) => t.Lexeme == "not" && tokens[i].Type is TokenType.FUN or TokenType.VAR)
            .Any();

    /// <summary>Reports a 'not', and reads it as the '!' it stands for so the rest still parses.</summary>
    private UnaryExpr Negated(Token not, Token first, bool bracketed, string advice, Expr operand)
    {
        Error(not, $"{WrongNot.MessageStart}; {advice}");
        wrongNots.Add(new WrongNot(not, first, Previous(), bracketed));
        return new UnaryExpr(not with { Type = TokenType.BANG, Lexeme = "!" }, operand);
    }

    private Expr Unary()
    {
        // "not x", which binds looser than a comparison where it is an operator, so "not a == b"
        // is "!(a == b)".
        if (
            IsNotAhead(
                TokenType.IDENTIFIER,
                TokenType.THIS,
                TokenType.SUPER,
                TokenType.TRUE,
                TokenType.FALSE,
                TokenType.NIL,
                TokenType.NUMBER,
                TokenType.STRING,
                TokenType.INTERPOLATION
            )
            || IsNotAhead(TokenType.LEFT_PAREN) && !DeclaresNot()
        )
        {
            Token not = Advance();
            Token first = Peek();
            Expr operand = Equality();
            return Negated(
                not,
                first,
                operand is BinaryExpr,
                "write '!' for it, as in !ready or !(a or b).",
                operand
            );
        }

        if (Match(TokenType.BANG, TokenType.MINUS, TokenType.TILDE))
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

        if (Match(TokenType.STAR_STAR))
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

        if (!OnNewLine() && Match(TokenType.PLUS_PLUS, TokenType.MINUS_MINUS))
        {
            Token op = Previous();
            CheckIncrementTarget(op, expr);
            return new UnaryExpr(op, expr, isPostfix: true);
        }

        return expr;
    }

    private void CheckIncrementTarget(Token op, Expr target)
    {
        if (target is not (VariableExpr or IndexExpr or GetExpr or SuperExpr))
            Error(op, "Invalid increment target.");
    }

    private Expr Call()
    {
        Expr expr = Primary();
        bool optional = false;

        while (true)
        {
            // "(" or "[" starting a line starts a new statement rather than calling or indexing.
            if (Check(TokenType.LEFT_PAREN) || Check(TokenType.LEFT_SQUARE))
            {
                if (OnNewLine())
                    break;
            }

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
                Expr index = Nested(Expression);
                ConsumeClosing(TokenType.RIGHT_SQUARE, "Expect ']' after index.");
                expr = new IndexExpr(expr, bracket, index);
            }
            else if (Match(TokenType.QUESTION_DOT))
            {
                optional = true;
                if (Match(TokenType.LEFT_SQUARE))
                {
                    Token bracket = Previous();
                    Expr index = Nested(Expression);
                    ConsumeClosing(TokenType.RIGHT_SQUARE, "Expect ']' after index.");
                    expr = new IndexExpr(expr, bracket, index, optional: true);
                }
                else if (Check(TokenType.IDENTIFIER))
                    expr = new GetExpr(expr, Advance(), optional: true);
                else
                {
                    Error(Peek(), "Expect property name or '[' after '?.'.");
                    break;
                }
            }
            else
                break;
        }

        return optional ? new OptionalChainExpr(expr) : expr;
    }

    private Expr FinishCall(Expr callee)
    {
        List<Expr> arguments = [];
        List<Token?>? names = null;
        if (!Check(TokenType.RIGHT_PAREN))
        {
            do
            {
                if (arguments.Count >= MaxParameters)
                    Error(Peek(), $"Can't have more than {MaxParameters} arguments.");

                // "timeout: 5": an argument for the parameter of that name.
                if (Check(TokenType.IDENTIFIER) && PeekAt(1).Type == TokenType.COLON)
                {
                    Token name = Advance();
                    Advance();
                    names ??= [.. arguments.Select(_ => (Token?)null)];
                    names.Add(name);
                    arguments.Add(Nested(Expression));
                    continue;
                }

                if (names != null)
                    Error(Peek(), "A named argument can only be followed by other named ones.");

                if (Match(TokenType.ELLIPSIS))
                {
                    Token dots = Previous();
                    arguments.Add(new SpreadExpr(dots, Nested(Expression)));
                }
                else
                    arguments.Add(Nested(Expression));
                names?.Add(null);
            } while (Match(TokenType.COMMA) && !Check(TokenType.RIGHT_PAREN));
        }

        Token paren = ConsumeClosing(TokenType.RIGHT_PAREN, "Expect ')' after arguments.");
        CallExpr call = new(callee, paren, arguments) { Names = names };
        if (names != null && call.HasSpread)
            Error(paren, "A call can't have both '...' and named arguments.");
        return call;
    }

    private Expr Primary()
    {
        if (Match(TokenType.FALSE))
            return new LiteralExpr(SmoltObject.False);
        if (Match(TokenType.TRUE))
            return new LiteralExpr(SmoltObject.True);
        if (Match(TokenType.NIL))
            return new LiteralExpr(SmoltObject.Nil);

        if (Match(TokenType.NUMBER, TokenType.STRING))
            return new LiteralExpr(Previous().Literal!.Value);

        if (Match(TokenType.INTERPOLATION))
            return Interpolation();

        if (Match(TokenType.SUPER))
        {
            Token keyword = Previous();
            Consume(TokenType.DOT, "Expect '.' after 'base'.");
            Token method = Consume(TokenType.IDENTIFIER, "Expect superclass method name.");
            return new SuperExpr(keyword, method);
        }

        if (Match(TokenType.THIS))
            return new ThisExpr(Previous());

        if (IsArrowAhead())
            return Arrow();

        if (IsOldFormLambdaAhead())
            return OldFormLambdaFunction();

        if (Match(TokenType.IDENTIFIER))
            return new VariableExpr(Previous());

        if (Match(TokenType.LEFT_PAREN))
        {
            Expr expr = Nested(Expression);
            ConsumeClosing(TokenType.RIGHT_PAREN, "Expect ')' after expression.");
            return new GroupingExpr(expr);
        }

        if (Match(TokenType.MATCH))
            return MatchExpression();

        if (Match(TokenType.LEFT_SQUARE))
            return List();

        if (Match(TokenType.LEFT_BRACE))
            return Map();

        // Something that can follow an expression means the expression is missing ("a + ;"):
        // stand in for it and carry on. Anything else is unexpected, so give up on the statement.
        ParseError error = Error(Peek(), "Expect expression.");
        if (CanFollowExpression())
            return new ErrorExpr(Peek());

        throw error;
    }

    /// <summary>
    /// "text ${a} more ${b} end", after its first piece: the pieces and the values between
    /// them joined with '+'. The first piece is a string (even when empty), and '+' with a
    /// string on the left converts the right side to its printed form.
    /// </summary>
    private Expr Interpolation()
    {
        Token piece = Previous();
        Expr result = new LiteralExpr(piece.Literal!.Value);
        while (true)
        {
            // The next piece of this string starts with the '}' that closes the "${".
            bool empty =
                Peek().Type is TokenType.INTERPOLATION or TokenType.STRING
                && Peek().Lexeme.StartsWith('}');
            Expr value = empty ? EmptyInterpolation() : Nested(Expression);
            result = new BinaryExpr(result, Plus(piece), value);

            if (Match(TokenType.INTERPOLATION))
            {
                piece = Previous();
            }
            else if (Match(TokenType.STRING))
            {
                piece = Previous();
                if (piece.Literal!.Value.GetString().Length > 0)
                    result = new BinaryExpr(
                        result,
                        Plus(piece),
                        new LiteralExpr(piece.Literal!.Value)
                    );
                return result;
            }
            else
            {
                // The scanner reports a "${" that is never closed.
                if (!IsAtEnd())
                    Error(Peek(), "Expect '}' to end the string's ${...}.");
                return result;
            }

            if (piece.Literal!.Value.GetString().Length > 0)
                result = new BinaryExpr(result, Plus(piece), new LiteralExpr(piece.Literal!.Value));
        }
    }

    private ErrorExpr EmptyInterpolation()
    {
        Error(Peek(), "Expect an expression inside ${...}.");
        return new ErrorExpr(Peek());
    }

    private static Token Plus(Token at) => new(TokenType.PLUS, "+", null, at.Line, at.Column);

    private bool CanFollowExpression() =>
        Peek().Type
            is TokenType.SEMICOLON
                or TokenType.RIGHT_PAREN
                or TokenType.RIGHT_SQUARE
                or TokenType.RIGHT_BRACE
                or TokenType.COMMA
                or TokenType.COLON
                or TokenType.EOF
        || current > 0 && Peek().Line > Previous().Line && StartsStatement(Peek().Type);

    private static bool StartsStatement(TokenType type) =>
        type
            is TokenType.CLASS
                or TokenType.FUN
                or TokenType.VAR
                or TokenType.FOR
                or TokenType.IF
                or TokenType.WHILE
                or TokenType.RETURN
                or TokenType.BREAK
                or TokenType.CONTINUE
                or TokenType.THROW
                or TokenType.YIELD
                or TokenType.TRY
                or TokenType.MATCH
                or TokenType.IMPORT;

    private Expr List()
    {
        Token opening = Previous();
        List<Expr> items = [];
        if (!Check(TokenType.RIGHT_SQUARE))
        {
            do
            {
                items.Add(ListItem());
            } while (Match(TokenType.COMMA) && !Check(TokenType.RIGHT_SQUARE));
        }

        ConsumeClosing(TokenType.RIGHT_SQUARE, "Expect ']' after list.");

        return new ListExpr(opening, items);
    }

    /// <summary>
    /// "{ name: "Ada", "content-type": "json", [key]: value }", after the '{'. A bare name as a
    /// key is that name as a string, as in JavaScript; a computed key goes in square brackets.
    /// </summary>
    private Expr Map()
    {
        Token opening = Previous();
        List<MapEntry> entries = [];
        if (!Check(TokenType.RIGHT_BRACE))
        {
            do
            {
                if (Check(TokenType.FOR) || Check(TokenType.IF))
                {
                    Expr element = ControlElement(MapItem);
                    entries.Add(new MapEntry(element, element, null));
                    continue;
                }

                entries.Add(MapEntryItem(allowShorthand: true));
            } while (Match(TokenType.COMMA) && !Check(TokenType.RIGHT_BRACE));
        }

        ConsumeClosing(TokenType.RIGHT_BRACE, "Expect '}' after map.");

        return new MapExpr(opening, entries);
    }

    /// <summary>A list literal's item: an expression, "...list", or a for or if element.</summary>
    private Expr ListItem() =>
        Check(TokenType.FOR) || Check(TokenType.IF) ? ControlElement(ListItem)
        : Match(TokenType.ELLIPSIS) ? new SpreadExpr(Previous(), Nested(Expression))
        : Nested(Expression);

    /// <summary>The element of a for or if in a map literal: an entry, or another for or if.</summary>
    private Expr MapItem() =>
        Check(TokenType.FOR) || Check(TokenType.IF)
            ? ControlElement(MapItem)
            : new MapEntryElement(MapEntryItem());

    /// <summary>
    /// "for (let x in xs) element" or "if (cond) element else element" in a list or map literal,
    /// at the 'for' or 'if'; element reads what follows, an item or a map entry.
    /// </summary>
    private Expr ControlElement(Func<Expr> element)
    {
        Token keyword = Advance();
        Consume(TokenType.LEFT_PAREN, $"Expect '(' after '{keyword.Lexeme}'.");
        if (keyword.Type == TokenType.FOR)
        {
            Token let = Consume(
                TokenType.VAR,
                "Expect 'let' after 'for (' in a list or map, as in [for (let x in xs) x * 2]."
            );
            Pattern target = Nested(Pattern);
            Pattern? position = null;
            if (Match(TokenType.COMMA))
            {
                position = target;
                if (position is not (BindingPattern or WildcardPattern))
                    Error(
                        Previous(),
                        "Expect a name before ',': the item's position, or a map's key."
                    );
                target = Nested(Pattern);
            }
            Consume(TokenType.IN, "Expect 'in' after the loop variable.");
            Expr collection = Nested(Expression);
            ConsumeClosing(TokenType.RIGHT_PAREN, "Expect ')' after the collection to loop over.");
            Expr body = element();
            return new ForElement(keyword, target, collection, body)
            {
                Span = SpanFrom(keyword),
                IsConst = let.Lexeme == "const",
                Position = position,
            };
        }

        Expr condition = Nested(Expression);
        ConsumeClosing(TokenType.RIGHT_PAREN, "Expect ')' after if condition.");
        Expr then = element();
        Expr? otherwise = Match(TokenType.ELSE) ? element() : null;
        return new IfElement(keyword, condition, then, otherwise);
    }

    /// <summary>One "key: value" or "...map" of a map literal.</summary>
    /// <param name="allowShorthand">
    /// Whether "name" alone means "name: name". Not after a for or if, where "for (let x in xs) x"
    /// would be the same key each time.
    /// </param>
    private MapEntry MapEntryItem(bool allowShorthand = false)
    {
        if (Match(TokenType.ELLIPSIS))
        {
            SpreadExpr spread = new(Previous(), Nested(Expression));
            return new MapEntry(spread, spread, null);
        }

        Token? name = null,
            keyToken = null;
        Expr key;
        if (Match(TokenType.IDENTIFIER))
        {
            name = keyToken = Previous();
            key = new LiteralExpr(new SmoltObject(name.Lexeme));
            if (allowShorthand && (Check(TokenType.COMMA) || Check(TokenType.RIGHT_BRACE)))
                return new MapEntry(key, new VariableExpr(name), name, keyToken)
                {
                    IsShorthand = true,
                };
        }
        else if (Match(TokenType.STRING, TokenType.NUMBER))
        {
            keyToken = Previous();
            key = new LiteralExpr(keyToken.Literal!.Value);
        }
        else if (Match(TokenType.LEFT_SQUARE))
        {
            key = Nested(Expression);
            ConsumeClosing(TokenType.RIGHT_SQUARE, "Expect ']' after a computed map key.");
        }
        else
        {
            throw Error(Peek(), "Expect a map key: a name, a string, a number or [expression].");
        }

        Consume(TokenType.COLON, "Expect ':' after a map key.");
        return new MapEntry(key, Nested(Expression), name, keyToken);
    }

    /// <summary>A match arm's condition, after its 'if': read up to the arm's '=>'.</summary>
    private Expr Guard()
    {
        int outer = guardNesting;
        guardNesting = nesting;
        try
        {
            return Expression();
        }
        finally
        {
            guardNesting = outer;
        }
    }

    /// <summary>
    /// True when the next tokens start an arrow function: "x =>" or "(" names ")" "=>".
    /// A bounded look-ahead, so "(x)" on its own is still a grouping.
    /// </summary>
    private bool IsArrowAhead()
    {
        // "Rect(w, h) if w == h => ...": the arrow is the arm's.
        if (nesting == guardNesting)
            return false;

        if (Check(TokenType.IDENTIFIER))
            return PeekAt(1).Type == TokenType.ARROW;

        if (!Check(TokenType.LEFT_PAREN))
            return false;

        // Names separated by commas, each perhaps with "= default" (whose brackets must balance).
        int i = current + 1;
        int depth = 0;
        while (tokens[i].Type != TokenType.EOF)
        {
            TokenType type = tokens[i].Type;
            if (depth == 0 && type == TokenType.RIGHT_PAREN)
            {
                if (tokens[i + 1].Type == TokenType.ARROW)
                    return true;

                // "(x): number => ...", a return hint; not "c ? (x) : y => y", whose ':' is the ternary's.
                if (
                    tokens[i + 1].Type != TokenType.COLON
                    || (current > 0 && Previous().Type == TokenType.QUESTION)
                )
                    return false;

                int after = AfterHint(i + 2);
                return after >= 0 && tokens[after].Type == TokenType.ARROW;
            }
            // A '{' where a parameter goes unpacks one: "({ width, height }) => ...".
            if (
                depth == 0
                && (
                    type is TokenType.SEMICOLON or TokenType.RIGHT_BRACE
                    || type == TokenType.LEFT_BRACE
                        && tokens[i - 1].Type
                            is not (TokenType.LEFT_PAREN or TokenType.COMMA or TokenType.EQUAL)
                )
            )
                return false;
            if (type is TokenType.LEFT_PAREN or TokenType.LEFT_SQUARE or TokenType.LEFT_BRACE)
                depth++;
            else if (
                type is TokenType.RIGHT_PAREN or TokenType.RIGHT_SQUARE or TokenType.RIGHT_BRACE
            )
                depth--;
            i++;
        }

        return false;
    }

    /// <summary>
    /// Looking ahead from <paramref name="i"/> for a hint as <see cref="Hint"/> reads one ("number",
    /// "shapes.Circle", "string | nil"): the position after it, or -1 when there isn't one.
    /// </summary>
    private int AfterHint(int i)
    {
        while (true)
        {
            if (tokens[i].Type == TokenType.NIL)
                i++;
            else if (tokens[i].Type == TokenType.IDENTIFIER)
            {
                // "function(Order): string | nil": the types it takes, then its result to the end.
                if (tokens[i].Lexeme == "function" && tokens[i + 1].Type == TokenType.LEFT_PAREN)
                {
                    int close = MatchingParen(i + 1);
                    if (close < 0)
                        return -1;
                    i = close + 1;
                    if (tokens[i].Type == TokenType.COLON)
                        return AfterHint(i + 1);
                    if (tokens[i].Type != TokenType.BAR)
                        return i;
                    i++;
                    continue;
                }

                i++;
                while (
                    tokens[i].Type == TokenType.DOT && tokens[i + 1].Type == TokenType.IDENTIFIER
                )
                    i += 2;

                // "list<Order>": skip to the matching '>', which may be half of a ">>".
                if (tokens[i].Type == TokenType.LESS)
                {
                    int depth = 0;
                    for (; tokens[i].Type != TokenType.EOF; i++)
                    {
                        depth += tokens[i].Type switch
                        {
                            TokenType.LESS => 1,
                            TokenType.GREATER => -1,
                            TokenType.GREATER_GREATER => -2,
                            TokenType.IDENTIFIER
                            or TokenType.NIL
                            or TokenType.DOT
                            or TokenType.COMMA
                            or TokenType.LEFT_PAREN
                            or TokenType.RIGHT_PAREN
                            or TokenType.COLON
                            or TokenType.BAR => 0,
                            _ => -1000,
                        };
                        if (depth <= 0)
                            break;
                    }

                    if (depth != 0)
                        return -1;
                    i++;
                }
            }
            else
                return -1;

            if (tokens[i].Type != TokenType.BAR)
                return i;
            i++;
        }
    }

    /// <summary>
    /// An arrow function. With a block body it runs its statements; with an expression
    /// body, the expression is returned, so "(x) => x * 2" is "(x) => { return x * 2 }".
    /// </summary>
    private Expr Arrow()
    {
        Token start = Peek();
        List<Token> parameters;
        List<ParameterDefault?>? defaults = null;
        List<TypeHint?> hints = [];
        List<Stmt> unpacking = [];
        bool hasRest = false;
        TypeHint? returns = null;
        if (Match(TokenType.LEFT_PAREN))
        {
            (parameters, defaults, hasRest, hints, unpacking) = Parameters();
            if (Match(TokenType.COLON))
                returns = Hint();
        }
        else
            parameters = [Advance()];

        Token arrow = Consume(TokenType.ARROW, "Expect '=>' after parameters.");

        List<Stmt> body;
        if (Check(TokenType.LEFT_BRACE))
        {
            body = [.. unpacking, .. Block(Advance())];
        }
        else
        {
            Token valueStart = Peek();
            Expr value = Expression();
            body =
            [
                .. unpacking,
                Stamped(
                    new ReturnStmt(arrow, value) { Line = valueStart.Line, File = valueStart.File }
                ),
            ];
        }

        return new LambdaExpression(start, parameters, body, defaults)
        {
            Span = SpanFrom(start),
            HasRest = hasRest,
            ParameterHints = hints,
            ReturnHint = returns,
        };
    }

    private Token PeekAt(int distance) => tokens[Math.Min(current + distance, tokens.Count - 1)];

    /// <summary>
    /// "lambda (x) { ... }", the form arrows replaced: the name lambda, a parenthesised list,
    /// perhaps a return hint, then '{' on the same line. No call is followed by a '{' there, so
    /// nothing that parses today looks like this.
    /// </summary>
    private bool IsOldFormLambdaAhead()
    {
        if (
            Peek() is not { Type: TokenType.IDENTIFIER, Lexeme: "lambda" }
            || PeekAt(1).Type != TokenType.LEFT_PAREN
        )
            return false;

        int close = MatchingParen(current + 1);
        if (close < 0)
            return false;

        int brace = close + 1;
        if (tokens[brace].Type == TokenType.COLON)
            brace = AfterHint(brace + 1);
        return brace >= 0
            && tokens[brace].Type == TokenType.LEFT_BRACE
            && tokens[brace].Line == tokens[close].Line;
    }

    /// <summary>
    /// "lambda (x) { ... }": an error, read as the arrow "(x) => { ... }" would be, so the rest of
    /// the script still parses and the quick fix can rewrite it.
    /// </summary>
    private Expr OldFormLambdaFunction()
    {
        Token keyword = Advance();
        Token open = Advance();
        Report(
            keyword,
            new Diagnostic(
                DiagnosticKind.Syntax,
                keyword.Line,
                keyword.Column,
                keyword.Lexeme.Length,
                OldFormLambda.Message,
                $" at '{keyword.Lexeme}'"
            )
        );

        (
            List<Token> parameters,
            List<ParameterDefault?> defaults,
            bool hasRest,
            List<TypeHint?> hints,
            List<Stmt> unpacking
        ) = Parameters();
        TypeHint? returns = Match(TokenType.COLON) ? Hint() : null;
        Token brace = Consume(TokenType.LEFT_BRACE, "Expect '{' before the function's body.");
        oldFormLambdas.Add(new OldFormLambda(keyword, open, brace));
        List<Stmt> body = [.. unpacking, .. Block(brace)];

        return new LambdaExpression(keyword, parameters, body, defaults)
        {
            Span = SpanFrom(keyword),
            HasRest = hasRest,
            ParameterHints = hints,
            ReturnHint = returns,
        };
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

            // A line break ends a statement too ('nesting' is back to the statement's own by now).
            if (OnNewLine())
                return;

            switch (Peek().Type)
            {
                case TokenType.CLASS:
                case TokenType.FUN:
                case TokenType.VAR:
                case TokenType.FOR:
                case TokenType.IF:
                case TokenType.WHILE:
                case TokenType.RETURN:
                case TokenType.BREAK:
                case TokenType.CONTINUE:
                case TokenType.THROW:
                case TokenType.YIELD:
                case TokenType.TRY:
                case TokenType.MATCH:
                case TokenType.IMPORT:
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
            bool methodStart =
                Check(TokenType.IDENTIFIER)
                && IsFirstOnLine(current)
                && tokens[current + 1].Type is TokenType.LEFT_PAREN or TokenType.LEFT_BRACE;
            bool staticStart = Check(TokenType.STATIC) && IsFirstOnLine(current);
            if (
                methodStart
                || staticStart
                || Peek().Type is TokenType.FUN or TokenType.CLASS or TokenType.VAR
            )
                return;

            Advance();
        }
    }

    /// <summary>
    /// Ends a statement: at a ';', or with nothing at the end of a line, before a '}' or at
    /// the end of the file. Anything else on the same line is a mistake, so this throws.
    /// </summary>
    private void ConsumeSemicolon(string message)
    {
        if (Match(TokenType.SEMICOLON))
            return;

        // An 'else' ends an 'if' body on its line: if (c) a = 1 else a = 2. Where no 'if' is
        // waiting for it, the 'else' is reported as the next statement.
        Token next = Peek();
        if (
            next.Type is TokenType.EOF or TokenType.RIGHT_BRACE or TokenType.ELSE
            || current > 0 && next.Line > Previous().Line
        )
            return;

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
        bool assume =
            next.Type is TokenType.SEMICOLON or TokenType.RIGHT_BRACE or TokenType.EOF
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
        Report(
            token,
            new Diagnostic(
                DiagnosticKind.Syntax,
                token.Line,
                token.Column,
                token.Lexeme.Length,
                message,
                where
            )
        );
        return new ParseError(token, message);
    }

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
        if (Check(type))
            return Advance();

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
        if (IsAtEnd())
            return false;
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
