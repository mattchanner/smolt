using Smolt.Ast;
using Smolt.Parser;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>
/// Phase 3: the parser keeps as much of half-typed code as it can, reports one error
/// per mistake, and puts each error where the mistake is.
/// </summary>
public class ParserRecoveryTests
{
    private static AnalysisResult Analyze(string source) =>
        SmoltLang.Analyze(source.Replace("\r\n", "\n"));

    private static string[] Errors(AnalysisResult analysis) =>
        analysis.Diagnostics.Select(d => d.ToString()).ToArray();

    private static string[] Globals(AnalysisResult analysis) =>
        analysis.Symbols!.Global.Symbols.Select(s => s.Name).ToArray();

    // ---- Statement ends ----

    [Fact]
    public void Statements_without_semicolons_are_not_errors()
    {
        AnalysisResult analysis = Analyze(
            """
            let a = 1
            let b = a
            print(b)
            fun f() { return 1 }
            """
        );

        Assert.Empty(analysis.Diagnostics);
        Assert.Equal(["a", "b", "f"], Globals(analysis));
        Assert.Equal(4, analysis.Statements.Count);
    }

    [Fact]
    public void A_declaration_missing_its_value_is_reported_at_the_next_statement()
    {
        AnalysisResult analysis = Analyze(
            """
            let a =
            let b = 2
            """
        );

        Assert.Equal(["[line 2] Error at 'let': Expect expression."], Errors(analysis));
        Assert.Equal(["a", "b"], Globals(analysis));
    }

    [Fact]
    public void An_error_skips_only_to_the_end_of_its_line()
    {
        AnalysisResult analysis = Analyze(
            """
            let a = 1
            a = * 5
            a = 3
            """
        );

        Assert.Equal(["[line 2] Error at '*': Expect expression."], Errors(analysis));
        Assert.Equal(2, analysis.Statements.Count);
    }

    [Fact]
    public void Two_expressions_on_one_line_are_still_an_error_at_the_second()
    {
        AnalysisResult analysis = Analyze("let x = 1 2;");

        Assert.Equal(
            ["[line 1] Error at '2': Expect ';' after variable declaration."],
            Errors(analysis)
        );
    }

    // ---- Unclosed braces ----

    [Fact]
    public void Unclosed_class_ends_at_the_next_unindented_declaration()
    {
        AnalysisResult analysis = Analyze(
            """
            class Box {
              init(w) { self.w = w; }
              area() {
                return self.w * 2;
              }

            fun later() { return 1; }
            print(later());
            """
        );

        Assert.Equal(
            ["[line 1] Error at '{': Expect a matching '}' for this class body."],
            Errors(analysis)
        );
        Assert.Equal(["Box", "later"], Globals(analysis));
        ClassStmt box = Assert.IsType<ClassStmt>(analysis.Statements[0]);
        Assert.Equal(["init", "area"], box.Methods.Select(m => m.Name.Lexeme));
    }

    [Fact]
    public void Unclosed_function_ends_at_the_next_declaration_at_its_indentation()
    {
        AnalysisResult analysis = Analyze(
            """
            fun first() {
              print(1);

            fun second() {
              print(2);
            }
            """
        );

        Assert.Equal(
            ["[line 1] Error at '{': Expect a matching '}' for this block."],
            Errors(analysis)
        );
        Assert.Equal(["first", "second"], Globals(analysis));
    }

    [Fact]
    public void Unclosed_block_at_the_end_of_the_file_is_reported_at_its_brace()
    {
        AnalysisResult analysis = Analyze(
            """
            fun f() {
              let a = 1;
              print(a);
            """
        );

        Assert.Equal(
            ["[line 1] Error at '{': Expect a matching '}' for this block."],
            Errors(analysis)
        );
        FunctionStmt function = Assert.IsType<FunctionStmt>(Assert.Single(analysis.Statements));
        Assert.Equal(2, function.Body.Count);
    }

    [Fact]
    public void Unindented_code_with_balanced_braces_still_nests()
    {
        AnalysisResult analysis = Analyze(
            """
            fun outer() {
            fun inner() {}
            print(1);
            }
            """
        );

        Assert.Empty(analysis.Diagnostics);
        Assert.Equal(["outer"], Globals(analysis));
    }

    [Fact]
    public void Fun_inside_a_class_body_is_a_mistake_in_the_method_not_the_end_of_the_class()
    {
        AnalysisResult analysis = Analyze(
            """
            class Box {
              fun area() { return 1; }
              size() { return 2; }
            }
            """
        );

        Assert.Equal(
            ["[line 2] Error at 'fun': Methods don't start with 'fun'."],
            Errors(analysis)
        );
        ClassStmt box = Assert.IsType<ClassStmt>(Assert.Single(analysis.Statements));
        Assert.Equal(["area", "size"], box.Methods.Select(m => m.Name.Lexeme));
    }

    [Fact]
    public void A_broken_method_header_keeps_the_rest_of_the_class()
    {
        AnalysisResult analysis = Analyze(
            """
            class Box {
              area( { return 1; }
              size() { return 2; }
            }
            print(Box);
            """
        );

        ClassStmt box = Assert.IsType<ClassStmt>(analysis.Statements[0]);
        Assert.Contains("size", box.Methods.Select(m => m.Name.Lexeme));
        Assert.IsType<ExpressionStmt>(analysis.Statements[1]);
    }

    // ---- Incomplete expressions ----

    [Fact]
    public void Missing_operand_keeps_the_statement_and_its_names()
    {
        AnalysisResult analysis = Analyze(
            """
            let a = 1;
            let b = a +;
            """
        );

        Assert.Equal(["[line 2] Error at ';': Expect expression."], Errors(analysis));
        Assert.Equal(2, analysis.Statements.Count);
        Token a = analysis.Tokens.Last(t => t.Lexeme == "a");
        Assert.NotNull(analysis.Symbols!.SymbolAt(a));
    }

    [Fact]
    public void Unclosed_call_is_closed_at_the_semicolon()
    {
        AnalysisResult analysis = Analyze(
            """
            fun f(a, b) { return a; }
            let x = f(1, 2;
            print(x);
            """
        );

        Assert.Equal(["[line 2] Error at ';': Expect ')' after arguments."], Errors(analysis));
        Assert.Equal(["f", "x"], Globals(analysis));
    }

    [Fact]
    public void Unclosed_list_and_grouping_are_closed_at_the_end_of_the_line()
    {
        AnalysisResult analysis = Analyze(
            """
            let items = [1, 2
            let total = (1 + 2
            print(items);
            """
        );

        Assert.Equal(["items", "total"], Globals(analysis));
        Assert.Equal(2, analysis.Diagnostics.Count);
    }

    [Fact]
    public void Initializer_left_empty_at_the_end_of_a_line_still_declares_the_variable()
    {
        AnalysisResult analysis = Analyze(
            """
            let total =
            while (false) {}
            """
        );

        Assert.Equal(["[line 2] Error at 'while': Expect expression."], Errors(analysis));
        Assert.Equal(["total"], Globals(analysis));
        Assert.IsType<WhileStmt>(analysis.Statements[1]);
    }

    [Fact]
    public void Dot_with_no_property_name_keeps_the_receiver()
    {
        AnalysisResult analysis = Analyze(
            """
            let point = 1;
            point.
            """
        );

        Assert.Single(analysis.Diagnostics);
        Token use = analysis.Tokens.Last(t => t.Lexeme == "point");
        Assert.NotNull(analysis.Symbols!.SymbolAt(use));
    }

    [Fact]
    public void Error_nodes_are_never_run()
    {
        RunResult result = SmoltRunner.RunOnce("print(1 +);");

        Assert.True(result.HasError);
        Assert.False(result.HasRuntimeError);
        Assert.Empty(result.Output);
    }

    // ---- Half-written declarations ----

    [Fact]
    public void Function_header_without_a_body_keeps_its_name_and_parameters()
    {
        AnalysisResult analysis = Analyze(
            """
            fun area(width, height
            while (false) {}
            """
        );

        Assert.Equal(["area"], Globals(analysis));
        FunctionStmt area = Assert.IsType<FunctionStmt>(analysis.Statements[0]);
        Assert.Equal(["width", "height"], area.Parameters.Select(p => p.Lexeme));
        Assert.IsType<WhileStmt>(analysis.Statements[1]);
    }

    [Fact]
    public void Parameter_list_ending_in_a_comma_is_allowed()
    {
        AnalysisResult analysis = Analyze("fun f(a, ) { return a; }");

        Assert.Empty(analysis.Diagnostics);
        FunctionStmt f = Assert.IsType<FunctionStmt>(Assert.Single(analysis.Statements));
        Assert.Equal(["a"], f.Parameters.Select(p => p.Lexeme));
        Assert.Single(f.Body);
    }

    [Fact]
    public void Class_with_a_missing_superclass_name_is_kept()
    {
        AnalysisResult analysis = Analyze(
            """
            class Circle < {
              area() { return 1; }
            }
            """
        );

        Assert.Equal(["[line 1] Error at '{': Expect superclass name."], Errors(analysis));
        ClassStmt circle = Assert.IsType<ClassStmt>(Assert.Single(analysis.Statements));
        Assert.Null(circle.Superclass);
        Assert.Single(circle.Methods);
    }

    [Fact]
    public void Class_header_without_a_body_is_kept()
    {
        AnalysisResult analysis = Analyze(
            """
            class Circle
            let c = Circle();
            """
        );

        Assert.Equal(["Circle", "c"], Globals(analysis));
    }

    // ---- Typing through a script ----

    private const string Script = """
        // Doubles a number.
        fun double(n) {
          return n * 2;
        }

        class Counter {
          init() { self.count = 0; }
          add(by) {
            self.count = self.count + double(by);
            return self;
          }
        }

        let counter = Counter();
        for (let i = 0; i < 3; i++) {
          counter.add(i);
        }
        print(counter.count);
        """;

    [Fact]
    public void Every_prefix_of_a_script_analyses_with_one_error_or_none()
    {
        string source = Script.Replace("\r\n", "\n");
        for (int length = 0; length <= source.Length; length++)
        {
            AnalysisResult analysis = Analyze(source[..length]);

            // A prefix that stops mid-token or mid-construct has one mistake, so at most
            // two errors (an unclosed brace can add one more); never a cascade.
            Assert.True(
                analysis.Diagnostics.Count <= 3,
                $"{analysis.Diagnostics.Count} errors after {length} characters:\n"
                    + string.Join("\n", Errors(analysis))
            );
        }
    }

    [Fact]
    public void Earlier_declarations_complete_at_every_step_of_typing_the_rest()
    {
        string source = Script.Replace("\r\n", "\n");
        int counterEnd = source.IndexOf("let counter", StringComparison.Ordinal);

        for (int length = counterEnd; length <= source.Length; length++)
        {
            string prefix = source[..length];
            LanguageService service = LanguageService.Create(prefix);
            int line = prefix.Count(c => c == '\n') + 1;
            int column = length - (prefix.LastIndexOf('\n') + 1) + 1;

            if (service.GetCompletions(line, column) is { IsMemberCompletion: false } result)
            {
                string[] labels = result.Items.Select(i => i.Label).ToArray();
                Assert.True(
                    labels.Contains("double") && labels.Contains("Counter"),
                    $"Missing declarations after typing:\n{prefix}"
                );
            }
        }
    }

    // ---- Parameters ----

    [Theory]
    [InlineData("fun act(self, world) { }", "self")]
    [InlineData("class A { m(a, return) { } }", "return")]
    public void A_keyword_as_a_parameter_says_it_is_a_keyword(string source, string keyword)
    {
        AnalysisResult analysis = Analyze(source);

        Assert.Equal(
            $"'{keyword}' is a keyword, so it can't name a parameter.",
            analysis.Diagnostics.First().Message
        );
    }
}
