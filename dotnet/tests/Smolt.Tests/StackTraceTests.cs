namespace Smolt.Tests;

/// <summary>A runtime error's script stack trace: the calls in progress when it happened, innermost first.</summary>
public sealed class StackTraceTests : IDisposable
{
    private readonly string folder = Path.Combine(
        AppContext.BaseDirectory,
        "stack-trace-tests",
        Guid.NewGuid().ToString("N")
    );
    private readonly StringWriter output = new(),
        errors = new();

    public StackTraceTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private SmoltLang Create() =>
        new(output, errors)
        {
            BaseDirectory = folder,
            Locator = new Runtime.ModuleLocator(null, []),
        };

    private static string Describe(IEnumerable<ScriptStackFrame> trace) =>
        string.Join(
            " < ",
            trace.Select(f =>
                $"{f.Function}@{(f.File == null ? "" : Path.GetFileName(f.File) + ":")}{f.Line}"
            )
        );

    private Diagnostic RunFailing(string source)
    {
        SmoltLang smolt = Create();
        smolt.Run(source.Replace("\r\n", "\n"));
        return smolt.Diagnostics.Single(d => d.Kind == DiagnosticKind.Runtime);
    }

    [Fact]
    public void Each_function_the_error_passed_through_is_a_frame_with_the_line_it_was_on()
    {
        Diagnostic error = RunFailing(
            """
            fun half(n) {
              return n / missing
            }
            fun main() {
              let x = 1
              return half(x)
            }
            main()
            """
        );

        Assert.Equal("half@2 < main@6 < script@8", Describe(error.StackTrace));
        Assert.Equal(0, error.OmittedFrames);
    }

    [Fact]
    public void An_error_at_the_top_level_has_one_frame()
    {
        Diagnostic error = RunFailing("let a = 1\nlet b = a()");

        Assert.Equal("script@2", Describe(error.StackTrace));
    }

    [Fact]
    public void A_function_called_by_a_native_is_a_frame_and_the_native_is_not()
    {
        Diagnostic error = RunFailing(
            """
            fun check(n) {
              assert(n < 2, "too big")
            }
            let xs = [1, 2]
              .map(n => check(n))
            """
        );

        Assert.Equal("Assertion failed: too big", error.Message);
        Assert.Equal("check@2 < <lambda>@5 < script@5", Describe(error.StackTrace));
    }

    [Fact]
    public void An_error_in_a_native_is_placed_at_the_call_in_the_function()
    {
        Diagnostic error = RunFailing(
            """
            fun parse(text) {
              return "x".repeat(text)
            }
            parse("many")
            """
        );

        Assert.Equal("parse@2 < script@4", Describe(error.StackTrace));
    }

    [Fact]
    public void Methods_getters_and_constructors_are_frames()
    {
        Diagnostic error = RunFailing(
            """
            class Box {
              init(size) { self.size = size }
              area { return self.size * self.depth }
              describe() { return "area ${self.area}" }
            }
            Box(2).describe()
            """
        );

        Assert.Equal("area (getter)@3 < describe@4 < script@6", Describe(error.StackTrace));
    }

    [Fact]
    public void Frames_in_an_imported_file_name_it()
    {
        File.WriteAllText(
            Path.Combine(folder, "shapes.smolt"),
            "fun area(r) {\n  return r * missing\n}\nlet unit = area(1)\n"
        );

        Diagnostic error = RunFailing(
            """
            print("start")
            import "shapes.smolt" as shapes
            """
        );

        Assert.Equal(
            "area@shapes.smolt:2 < shapes.smolt@shapes.smolt:4 < script@2",
            Describe(error.StackTrace)
        );
        Assert.EndsWith("shapes.smolt", error.File);
    }

    [Fact]
    public void A_function_the_host_called_has_no_script_frame_above_it()
    {
        SmoltLang smolt = Create();
        smolt.Run("fun inner() { return nil + 1 }\nfun outer() {\n  return inner()\n}");

        ScriptException error = Assert.Throws<ScriptException>(() => smolt.Call("outer"));

        Assert.Equal("inner@1 < outer@3", Describe(error.ScriptStackTrace));
        Assert.Same(error.Diagnostics.Single().StackTrace, error.ScriptStackTrace);
    }

    [Fact]
    public void An_error_caught_by_the_script_leaves_nothing_behind()
    {
        Diagnostic error = RunFailing(
            """
            fun risky() { throw "first" }
            fun safe() {
              try { risky() } catch (e) { }
              return missing
            }
            safe()
            """
        );

        Assert.Equal("safe@4 < script@6", Describe(error.StackTrace));
    }

    [Fact]
    public void An_error_going_on_after_a_finally_keeps_its_frames()
    {
        Diagnostic error = RunFailing(
            """
            fun inner() { throw "no" }
            fun outer() {
              try { inner() } finally { print("tidied") }
            }
            outer()
            """
        );

        Assert.Equal("inner@1 < outer@3 < script@5", Describe(error.StackTrace));
        Assert.Equal("tidied", output.ToString().Trim());
    }

    [Fact]
    public void A_deep_stack_keeps_its_innermost_and_outermost_frames()
    {
        Diagnostic error = RunFailing("fun f(n) {\n  return f(n + 1)\n}\nf(0)");

        Assert.Equal("Stack overflow.", error.Message);
        Assert.Equal(ScriptStackFrame.Most, error.StackTrace.Count);
        Assert.Equal(
            Runtime.Interpreter.DefaultMaxCallDepth + 1 - ScriptStackFrame.Most,
            error.OmittedFrames
        );
        Assert.All(error.StackTrace.SkipLast(1), frame =>
            Assert.Equal(("f", 2), (frame.Function, frame.Line))
        );
        Assert.Equal(("script", 4), (error.StackTrace[^1].Function, error.StackTrace[^1].Line));
    }

    [Fact]
    public void Diagnostics_found_before_running_have_no_stack_trace()
    {
        SmoltLang smolt = Create();
        smolt.Run("let = 1");

        Assert.Empty(smolt.Diagnostics.Single().StackTrace);
    }

    [Fact]
    public void A_frame_prints_as_its_function_and_place()
    {
        Assert.Equal(
            "area (shapes.smolt line 3)",
            new ScriptStackFrame("area", Path.Combine(folder, "shapes.smolt"), 3, 5).ToString()
        );
        Assert.Equal("script (line 9)", new ScriptStackFrame("script", null, 9, 1).ToString());
    }
}
