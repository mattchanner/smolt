using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>compare(other) ordering, block comments, **= and ??=, and sleep.</summary>
public class LanguageAdditionsTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.Equal("", result.Errors);
        return result.Output;
    }

    private const string Money = """
        class Money {
            init(cents) { self.cents = cents }
            compare(other) { return self.cents - other.cents }
            toString() { return "$" + str(self.cents) }
        }

        """;

    [Fact]
    public void Compare_orders_instances_for_comparison_operators()
    {
        string[] output = Run(
            Money
                + "print(Money(5) < Money(7), Money(5) >= Money(7), Money(3) <= Money(3), Money(9) > Money(1))"
        );

        Assert.Equal(["true false true true"], output);
    }

    [Fact]
    public void Compare_orders_sort_min_and_max()
    {
        string[] output = Run(
            Money
                + """
                let all = [Money(9), Money(1), Money(5)]
                print(all.sort())
                print(all.min(), all.max())
                """
        );

        Assert.Equal(["[$1, $5, $9]", "$1 $9"], output);
    }

    [Fact]
    public void Compare_is_found_on_the_right_too()
    {
        string[] output = Run(
            """
            class Big { compare(other) { return 1 } }
            print(5 < Big(), 5 > Big())
            """
        );

        Assert.Equal(["true false"], output);
    }

    [Fact]
    public void Compare_must_return_a_number()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Bad { compare(other) { return "x" } }
            print(Bad() < Bad())
            """
        );

        Assert.Contains("Bad.compare(other) must return a number, not a string.", result.Errors);
    }

    [Fact]
    public void Instances_without_compare_still_cant_be_ordered()
    {
        RunResult result = SmoltRunner.RunOnce("class P {}\nprint(P() < P())");

        Assert.Contains(
            "Cannot apply operator '<' to an instance of P and an instance of P.",
            result.Errors
        );
    }

    [Fact]
    public void Block_comments_are_skipped_and_may_span_lines()
    {
        string[] output = Run(
            """
            /* a comment
               over two lines */ let a = 1 /* inline */ + 2
            print(a /* here too */)
            print("/* not a comment */")
            """
        );

        Assert.Equal(["3", "/* not a comment */"], output);
    }

    [Fact]
    public void An_unterminated_block_comment_is_reported_where_it_starts()
    {
        RunResult result = SmoltRunner.RunOnce("let a = 1\n  /* never ends\nprint(a)");

        Assert.Contains("[line 2] Error: Unterminated comment.", result.Errors);
    }

    [Fact]
    public void A_block_comment_documents_what_follows()
    {
        LanguageService service = LanguageService.Create(
            """
            /**
             * Adds two numbers.
             * Exactly.
             */
            fun add(a, b) { return a + b }
            add(1, 2)
            """.Replace("\r\n", "\n")
        );

        Assert.StartsWith("Adds two numbers.\nExactly.\n\n", service.GetHover(6, 1)?.Documentation);
    }

    [Fact]
    public void Completion_is_quiet_inside_a_block_comment()
    {
        LanguageService service = LanguageService.Create("/* pri */\nlet x = 1");

        Assert.Empty(service.GetCompletions(1, 7).Items);
        Assert.NotEmpty(service.GetCompletions(2, 9).Items);
    }

    [Fact]
    public void The_formatter_keeps_block_comments()
    {
        string source =
            "/* top\n   comment */\nlet a = 1 /* after */\nfun f() {\n    /* inside */\n    return a\n}\n";

        Assert.Equal(source, Formatter.Format(source));
    }

    [Fact]
    public void Caret_is_not_an_operator_and_says_to_write_star_star()
    {
        RunResult power = SmoltRunner.RunOnce("print(2 ^ 3)");
        RunResult assign = SmoltRunner.RunOnce("let a = 2\na ^= 3");

        Assert.Contains("'^' isn't an operator; write '**' for a power.", power.Errors);
        Assert.Contains("'^=' isn't an operator; write '**=' for a power.", assign.Errors);
        Assert.DoesNotContain("Expect", power.Errors);
    }

    [Fact]
    public void Star_star_equals_raises_an_item_to_a_power()
    {
        string[] output = Run("let xs = [3]\nxs[0] **= 2\nprint(xs)");

        Assert.Equal(["[9]"], output);
    }

    [Fact]
    public void Star_star_is_power_too()
    {
        string[] output = Run("let a = 2\na **= 10\nprint(a)\nprint(3 ** 2)\nprint(2 * 3)");

        Assert.Equal(["1024", "9", "6"], output);
    }

    [Fact]
    public void A_power_error_names_the_operator_as_written()
    {
        RunResult result = SmoltRunner.RunOnce("print(\"a\" ** 2)");

        Assert.Contains("Cannot apply operator '**' to a string and a number.", result.Errors);
    }

    [Fact]
    public void Coalescing_assignment_sets_only_nil_and_evaluates_only_then()
    {
        string[] output = Run(
            """
            let calls = 0
            fun next() { calls++; return calls }
            let a = nil
            a ??= next()
            a ??= next()
            let m = { n: nil }
            m.n ??= "set"
            m.n ??= "again"
            let xs = [nil, 1]
            xs[0] ??= "x"
            xs[1] ??= "y"
            print(a, calls, m.n, xs)
            print(a ??= 5)
            """
        );

        Assert.Equal(["1 1 set [\"x\", 1]", "1"], output);
    }

    [Fact]
    public void Coalescing_assignment_on_a_constant_is_refused()
    {
        RunResult result = SmoltRunner.RunOnce("const a = nil\na ??= 1");

        Assert.Contains("'a' is a constant", result.Errors);
    }

    [Fact]
    public void Sleep_waits()
    {
        string[] output = Run(
            """
            let start = clock()
            sleep(0.15)
            print(clock() - start >= 0.14)
            sleep(0)
            """
        );

        Assert.Equal(["true"], output);
    }

    [Theory]
    [InlineData("sleep(-1)", "sleep needs a number of seconds from 0 up, not -1.")]
    [InlineData("sleep(\"1\")", "sleep needs a number of seconds, not a string.")]
    public void Sleep_needs_a_number_of_seconds(string source, string message) =>
        Assert.Contains(message, SmoltRunner.RunOnce(source).Errors);

    [Fact]
    public void A_time_limit_ends_a_sleep()
    {
        StringWriter errors = new();
        SmoltLang smolt = new(new StringWriter(), errors)
        {
            Timeout = TimeSpan.FromMilliseconds(100),
        };
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();

        smolt.Run("sleep(30)");

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10));
        Assert.True(smolt.HasRuntimeError);
    }

    [Fact]
    public void A_match_guard_may_end_in_a_name_before_the_arrow()
    {
        string[] output = Run(
            """
            data class Rect(w, h)
            for (let r in [Rect(2, 2), Rect(1, 2)]) {
                print(match (r) {
                    Rect(w, h) if w == h => "square"
                    _ if [1].any(x => x > 0) => "oblong"
                })
            }
            """
        );

        Assert.Equal(["square", "oblong"], output);
    }
}
