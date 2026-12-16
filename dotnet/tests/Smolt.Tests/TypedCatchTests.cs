using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Several catch blocks per try, each with an optional type and guard.</summary>
public class TypedCatchTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.Equal("", result.Errors);
        return result.Output;
    }

    private const string Errors = """
        class NetworkError { init(message) { self.message = message } }
        class Timeout < NetworkError {}

        fun attempt(what) {
            try {
                what()
            } catch (e: Timeout) {
                print("timeout " + e.message)
            } catch (e: NetworkError) {
                print("network " + e.message)
            } catch (e: Error if e.kind == "index") {
                print("index")
            } catch (e: string | number) {
                print("plain ${e}")
            }
        }

        """;

    [Fact]
    public void The_first_catch_whose_type_fits_runs()
    {
        string[] output = Run(
            Errors
                + """
                attempt(() => { throw Timeout("slow") })
                attempt(() => { throw NetworkError("down") })
                attempt(() => [1][5])
                attempt(() => { throw "oops" })
                attempt(() => { throw 42 })
                """
        );

        Assert.Equal(["timeout slow", "network down", "index", "plain oops", "plain 42"], output);
    }

    [Fact]
    public void An_error_no_catch_takes_goes_on_unchanged()
    {
        RunResult result = SmoltRunner.RunOnce(Errors + "attempt(() => nothing())");

        Assert.Contains("Undefined variable 'nothing'.\n[line 17]", result.Errors);
        Assert.Empty(result.Output);
    }

    [Fact]
    public void Finally_runs_when_no_catch_takes_the_error()
    {
        string[] output = Run(
            """
            try {
                try { throw true } catch (e: string) { print("no") } finally { print("finally") }
            } catch (e) {
                print("outer ${e}")
            }
            """
        );

        Assert.Equal(["finally", "outer true"], output);
    }

    [Fact]
    public void A_guard_may_turn_an_error_away()
    {
        string[] output = Run(
            """
            for (let n in [1, 2]) {
                try { throw n }
                catch (e if e > 1) { print("big ${e}") }
                catch (e) { print("small ${e}") }
            }
            """
        );

        Assert.Equal(["small 1", "big 2"], output);
    }

    [Fact]
    public void Nil_is_taken_only_by_a_catch_that_says_nil()
    {
        string[] output = Run(
            """
            try {
                try { throw nil } catch (e: string) { print("string") }
            } catch (e: nil) {
                print("nil")
            }
            """
        );

        Assert.Equal(["nil"], output);
    }

    [Fact]
    public void A_type_that_names_nothing_takes_nothing()
    {
        string[] output = Run(
            """
            try { throw 1 } catch (_: Missing) { print("no") } catch (e) { print("yes") }
            """
        );

        Assert.Equal(["yes"], output);
    }

    [Fact]
    public void Traits_and_enums_are_types_a_catch_can_name()
    {
        string[] output = Run(
            """
            trait Retryable { retry() { return true } }
            class Busy with Retryable {}
            enum Code { Bad, Worse }
            for (let thrown in [Busy(), Code.Worse]) {
                try { throw thrown }
                catch (e: Retryable) { print("retry ${e.retry()}") }
                catch (e: Code) { print("code ${e.name}") }
            }
            """
        );

        Assert.Equal(["retry true", "code Worse"], output);
    }

    [Fact]
    public void A_catch_after_one_that_takes_everything_is_refused()
    {
        RunResult result = SmoltRunner.RunOnce("try { } catch (e) { } catch (f: string) { }");

        Assert.Contains(
            "Error at 'catch': The catch before this one takes every error, so this one would never run.",
            result.Errors
        );
    }

    [Fact]
    public void The_editor_types_the_caught_value_by_its_hint()
    {
        LanguageService service = LanguageService.Create(
            """
            class NetworkError { init(message) { self.message = message } }
            try { } catch (e: NetworkError) {
                e.
            }
            """.Replace("\r\n", "\n")
        );

        Assert.Contains(service.GetCompletions(3, 7).Items, item => item.Label == "message");
    }

    [Fact]
    public void The_editor_reports_a_catch_type_that_names_nothing()
    {
        LanguageService service = LanguageService.Create("try { } catch (e: Missing) { }");

        Assert.Contains(service.GetNameDiagnostics(), d => d.Message.Contains("'Missing'"));
    }

    [Fact]
    public void The_formatter_spaces_a_typed_catch()
    {
        Assert.Equal(
            "try {} catch (e: Error if e.kind == \"index\") {} catch (e: string | number) {}\n",
            Formatter.Format(
                "try { } catch (e:Error if e.kind==\"index\") { } catch(e : string|number) { }"
            )
        );
    }
}
