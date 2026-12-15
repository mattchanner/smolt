using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>"using (let name = value) { ... }": the value is disposed of however the block ends.</summary>
public class UsingTests
{
    private const string Resource = """
        class Res {
            init(name) { self.name = name }
            dispose() { print("disposed " + self.name) }
        }

        """;

    private static string[] Output(string source)
    {
        RunResult result = SmoltRunner.RunOnce(Resource + source);
        Assert.False(result.HasError, result.Errors);
        return result.Output;
    }

    [Fact]
    public void The_value_is_disposed_after_the_block()
    {
        Assert.Equal(
            ["in a", "disposed a", "after"],
            Output("using (let r = Res(\"a\")) {\n    print(\"in \" + r.name)\n}\nprint(\"after\")")
        );
    }

    [Fact]
    public void A_return_keeps_its_value_and_still_disposes()
    {
        Assert.Equal(
            ["disposed a", "42"],
            Output(
                """
                fun f() {
                    using (let r = Res("a")) {
                        return 42
                    }
                }
                print(f())
                """
            )
        );
    }

    [Fact]
    public void An_error_disposes_then_goes_on()
    {
        Assert.Equal(
            ["disposed b", "caught boom"],
            Output(
                """
                try {
                    using (const r = Res("b")) { throw "boom" }
                } catch (e) {
                    print("caught " + e)
                }
                """
            )
        );
    }

    [Fact]
    public void Break_and_continue_dispose_each_pass()
    {
        Assert.Equal(
            ["disposed 0", "body 1", "disposed 1", "disposed 2"],
            Output(
                """
                for (let i in range(5)) {
                    using (let r = Res(str(i))) {
                        if (i == 0) continue
                        if (i == 2) break
                        print("body " + str(i))
                    }
                }
                """
            )
        );
    }

    [Fact]
    public void The_value_held_at_the_start_is_disposed()
    {
        Assert.Equal(
            ["disposed first"],
            Output("using (let r = Res(\"first\")) {\n    r = Res(\"second\")\n}")
        );
    }

    [Fact]
    public void The_name_is_local_to_the_using()
    {
        RunResult result = SmoltRunner.RunOnce(
            Resource + "using (let r = Res(\"a\")) { }\nprint(r)"
        );
        Assert.True(result.HasRuntimeError);
        Assert.Contains("Undefined variable 'r'", result.Errors);
    }

    [Fact]
    public void Nil_is_allowed_and_ignored()
    {
        Assert.Equal(["ok"], Output("using (let r = nil) { print(\"ok\") }"));
    }

    [Fact]
    public void Something_that_cant_be_disposed_is_an_error_before_the_block_runs()
    {
        RunResult result = SmoltRunner.RunOnce("using (let r = 5) { print(\"ran\") }");
        Assert.Empty(result.Output);
        Assert.Contains("using needs something to dispose of", result.Errors);
        Assert.Contains("not a number", result.Errors);
    }

    [Fact]
    public void A_dotnet_object_is_disposed()
    {
        Disposable thing = new();
        StringWriter output = new();
        SmoltLang smolt = new(output, output);
        smolt.SetGlobal("thing", thing);
        smolt.Run("using (let t = thing) { print(t.disposed) }");

        Assert.False(smolt.HasError, output.ToString());
        Assert.Equal("False", output.ToString().Trim(), ignoreCase: true);
        Assert.True(thing.Disposed);
    }

    [Fact]
    public void A_dotnet_object_is_disposed_when_the_script_is_stopped()
    {
        Disposable thing = new();
        SmoltLang smolt = new(TextWriter.Null, TextWriter.Null) { MaxSteps = 1000 };
        smolt.SetGlobal("thing", thing);
        smolt.Run("using (let t = thing) { while (true) { } }");

        Assert.True(smolt.HasRuntimeError);
        Assert.True(thing.Disposed);
    }

    [Fact]
    public void A_variable_called_using_still_works()
    {
        Assert.Equal(
            ["3", "4"],
            Output(
                "let using = 3\nprint(using)\nfun f(using) { return using + 1 }\nprint(f(using))"
            )
        );
    }

    [Fact]
    public void The_keyword_has_hover_and_isnt_reported_as_undeclared()
    {
        LanguageService service = LanguageService.Create(
            Resource + "using (let r = Res(\"a\")) {\n    print(r.name)\n}\n"
        );

        Assert.DoesNotContain(service.GetNameDiagnostics(), d => d.Message.Contains("using"));
        Assert.Equal("using", service.GetHover(5, 2)?.Title);
    }

    [Fact]
    public void The_formatter_keeps_a_space_before_the_parenthesis()
    {
        Assert.Equal(
            "using (let r = open()) {\n    read(r)\n}\nusing(1)\n",
            Formatter.Format("using(let r=open()) {\nread(r)\n}\nusing (1)\n")
        );
    }

    public sealed class Disposable : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }
}
