using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>"match" where a value is expected gives the value of the first arm that fits.</summary>
public class MatchExpressionTests
{
    private static RunResult Run(string source) =>
        SmoltRunner.RunOnce(source.Replace("\r\n", "\n"));

    private static void AssertPrints(string source, params string[] output)
    {
        RunResult result = Run(source);
        Assert.False(result.HasError, result.Errors);
        Assert.Equal(output, result.Output);
    }

    [Fact]
    public void A_match_gives_the_value_of_the_first_arm_that_fits()
    {
        AssertPrints(
            """
            fun describe(value) {
              return match (value) {
                0 => "zero"
                "hi" => "a greeting"
                [first, _] => "a pair starting with ${first}"
                _ if type(value) == "number" => "the number ${value}"
                _ => "something else"
              }
            }
            print(describe(0))
            print(describe("hi"))
            print(describe([7, 8]))
            print(describe(12))
            print(describe(true))
            """,
            "zero",
            "a greeting",
            "a pair starting with 7",
            "the number 12",
            "something else"
        );
    }

    [Fact]
    public void Arms_can_be_separated_by_commas_on_one_line()
    {
        AssertPrints(
            """
            let n = 2
            let word = match (n) { 1 => "one", 2 => "two", _ => "many" }
            print(word)
            """,
            "two"
        );
    }

    [Fact]
    public void A_match_can_be_used_inside_other_expressions()
    {
        AssertPrints(
            """
            class Circle { init(r) { self.r = r } }
            class Square { init(s) { self.s = s } }
            fun area(shape) {
              return Math.round(match (shape) {
                Circle c => Math.PI * c.r ** 2
                Square s => s.s ** 2
              }, 2)
            }
            print(area(Circle(1)))
            print(area(Square(2)))
            print([1, 2, 3].map((x) => match (x % 2) { 0 => "even", _ => "odd" }))
            """,
            "3.14",
            "4",
            "[\"odd\", \"even\", \"odd\"]"
        );
    }

    [Fact]
    public void An_arm_value_can_carry_on_over_lines()
    {
        AssertPrints(
            """
            let total = match (3) {
              3 => 1 +
                2
              _ => 0
            }
            print(total)
            """,
            "3"
        );
    }

    [Fact]
    public void Names_bound_in_an_arm_are_local_to_it()
    {
        RunResult result = Run(
            """
            let x = match ([1, 2]) { [a, b] => a + b }
            print(a)
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Undefined variable 'a'.", result.Errors);
    }

    [Fact]
    public void No_arm_fitting_is_a_runtime_error()
    {
        RunResult result = Run(
            """
            let x = match (5) { 1 => "one" }
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("No arm of the match fits 5.", result.Errors);
    }

    [Fact]
    public void A_match_at_the_start_of_a_statement_is_still_a_statement()
    {
        AssertPrints(
            """
            match (1) {
              1 => print("one")
              _ => print("other")
            }
            """,
            "one"
        );
    }

    [Fact]
    public void Two_arms_on_one_line_need_a_comma()
    {
        RunResult result = Run("""let x = match (1) { 1 => "a" 2 => "b" }""");

        Assert.Contains(
            "Error at '2': Expect ',' or a new line after the match arm.",
            result.Errors
        );
    }

    [Fact]
    public void The_editor_knows_the_type_of_a_match_when_every_arm_agrees()
    {
        LanguageService service = LanguageService.Create(
            """
            let s = match (1) { 1 => "one", _ => "other" }
            s.
            """.Replace("\r\n", "\n")
        );

        CompletionResult result = service.GetCompletions(2, 3);

        Assert.True(result.IsMemberCompletion);
        Assert.Contains(result.Items, i => i.Label == "upper");
    }
}
