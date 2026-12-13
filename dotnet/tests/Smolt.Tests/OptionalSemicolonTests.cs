namespace Smolt.Tests;

/// <summary>A statement ends at a ';' or at the end of its line, so ';' is optional.</summary>
public class OptionalSemicolonTests
{
    private static RunResult Run(string source) =>
        SmoltRunner.RunOnce(source.Replace("\r\n", "\n"));

    private static void AssertPrints(string source, params string[] output)
    {
        RunResult result = Run("fun show(x) { print(x) }\n" + source);
        Assert.False(result.HasError, result.Errors);
        Assert.Equal(output, result.Output);
    }

    [Fact]
    public void A_script_needs_no_semicolons()
    {
        AssertPrints(
            """
            let total = 0
            fun add(n) {
              total += n
              return total
            }
            class Box {
              init(w) { self.w = w }
              area { return self.w * 2 }
            }
            add(1)
            add(2)
            print(total)
            print(Box(4).area)
            for (let i = 0; i < 2; i++) print(i)
            """,
            "3",
            "8",
            "0",
            "1"
        );
    }

    [Fact]
    public void Semicolons_still_separate_statements_on_one_line()
    {
        AssertPrints("let a = 1; let b = 2; print(a + b)", "3");
        AssertPrints("print(1);\nprint(2);", "1", "2");
    }

    [Fact]
    public void Two_statements_on_one_line_without_a_semicolon_are_an_error()
    {
        RunResult result = Run("print(1) print(2)");

        Assert.Contains("Error at 'print': Expect ';' after expression.", result.Errors);
    }

    [Fact]
    public void A_line_ending_in_an_operator_carries_on()
    {
        AssertPrints(
            """
            let a = 1 +
              2 *
              3
            let ok = a > 6 and
              a < 8
            print(a)
            print(ok)
            """,
            "7",
            "true"
        );
    }

    [Fact]
    public void A_line_starting_with_an_operator_that_cannot_start_a_statement_carries_on()
    {
        AssertPrints(
            """
            let a = 1
              + 2
              * 3
            let name = nil
              ?? "anon"
            let big = a > 5
              ? "big"
              : "small"
            print(a)
            print(name)
            print(big)
            """,
            "7",
            "anon",
            "big"
        );
    }

    [Fact]
    public void A_line_starting_with_a_dot_or_a_pipe_carries_on()
    {
        AssertPrints(
            """
            class Counter {
              init() { self.n = 0 }
              up() { self.n += 1; return self }
            }
            let c = Counter()
              .up()
              .up()
            print(c.n)
            fun double(x) { return x * 2 }
            3
              |> double
              |> show
            """,
            "2",
            "6"
        );
    }

    [Fact]
    public void A_line_break_inside_brackets_never_ends_a_statement()
    {
        AssertPrints(
            """
            fun sum(a, b, c) { return a + b + c }
            print(sum(
              1,
              2
              ,
              3
            ))
            let xs = [
              10
              -1
            ]
            print(xs)
            print(1
              - 2)
            """,
            "6",
            "[9]",
            "-1"
        );
    }

    [Fact]
    public void A_line_starting_with_a_bracket_starts_a_new_statement()
    {
        AssertPrints(
            """
            let f = 1
            (2 + 3) |> show
            let g = f
            [4, 5] |> show
            """,
            "5",
            "[4, 5]"
        );
    }

    [Fact]
    public void A_line_starting_with_a_minus_starts_a_new_statement()
    {
        AssertPrints(
            """
            let a = 5
            let b = a
            -b |> show
            print(b)
            """,
            "-5",
            "5"
        );
    }

    [Fact]
    public void A_line_starting_with_increment_applies_to_the_next_line()
    {
        AssertPrints(
            """
            let a = 1
            let b = 1
            let c = a
            ++b
            print(a)
            print(b)
            """,
            "1",
            "2"
        );
    }

    [Fact]
    public void A_return_with_its_value_on_the_next_line_returns_nil()
    {
        AssertPrints(
            """
            fun f() {
              return
                1
            }
            print(f())
            """,
            "nil"
        );
    }

    [Fact]
    public void A_lambda_body_inside_a_call_has_its_own_statements()
    {
        AssertPrints(
            """
            fun call(f) { return f() }
            print(call(lambda () {
              let a = 1
              -a |> show
              return a
            }))
            """,
            "-1",
            "1"
        );
    }

    [Fact]
    public void An_arrow_body_ends_at_the_end_of_its_line()
    {
        AssertPrints(
            """
            let f = x => x * 2
            print(f(3))
            """,
            "6"
        );
    }

    [Fact]
    public void Match_arms_need_no_semicolons()
    {
        AssertPrints(
            """
            match (2) {
              1 => print("one")
              2 => print("two")
              _ => print("many")
            }
            """,
            "two"
        );
    }
}
