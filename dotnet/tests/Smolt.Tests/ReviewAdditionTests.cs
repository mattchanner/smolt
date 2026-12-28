namespace Smolt.Tests;

/// <summary>
/// Classes that inherit from Error, assertions that show both sides, assertThrows, patterns with
/// alternatives and comparisons, lists in order, sorted(), and return hints checked at run time.
/// </summary>
public class ReviewAdditionTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private static string Error(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.True(result.HasError || result.HasRuntimeError, "no error");
        return result.Errors;
    }

    // ---- Errors of the script's own ----

    private const string Timeout = """
        class Timeout < Error {
            kind = "timeout"
            init(message, seconds) {
                base.init(message)
                self.seconds = seconds
            }
        }
        class Slow < Timeout {}
        fun fetch() {
            throw Slow("too slow", 5)
        }

        """;

    [Fact]
    public void A_class_may_inherit_from_Error()
    {
        Assert.Equal(
            [
                "too slow",
                "timeout 5 10",
                "true true true false",
                "[\"fetch (line 10)\"]",
                "failed: too slow",
                "instance",
            ],
            Run(
                Timeout
                    + """
                    try {
                        fetch()
                    } catch (e: Error if e.kind == "timeout") {
                        print(e)
                        print(e.kind, e.seconds, e.line)
                        print(e is Error, e is Timeout, e is Slow, Error("x") is Timeout)
                        print(e.stack)
                        print("failed: ${e}")
                        print(type(e))
                    }
                    """
            )
        );
    }

    [Fact]
    public void An_error_class_without_an_init_takes_a_message_kind_and_cause()
    {
        Assert.Equal(
            ["bad bad-kind first", "Plain error nil", "Plain"],
            Run(
                """
                class Plain < Error {}
                let e = Plain("bad", "bad-kind", Error("first"))
                print(e.message, e.kind, e.cause)
                let other = Plain()
                print(other, other.kind, other.cause)
                print(other)
                """
            )
        );
    }

    [Fact]
    public void An_uncaught_error_of_the_scripts_own_reports_its_message()
    {
        string errors = Error(Timeout + "fetch()");
        Assert.Contains("too slow", errors);
        Assert.Contains("[line 10]", errors);
    }

    [Fact]
    public void Error_takes_a_cause_and_a_thrown_one_has_its_stack()
    {
        Assert.Equal(
            ["outer inner", "[\"f (line 2)\"]", "nil"],
            Run(
                """
                fun f() {
                    throw Error("inner")
                }
                try {
                    try { f() } catch (e) { throw Error("outer", cause: e) }
                } catch (e) {
                    print(e, e.cause)
                    print(e.cause.stack)
                    print(e.cause.cause)
                }
                """
            )
        );
    }

    [Fact]
    public void Error_hints_and_patterns_take_a_subclass()
    {
        Assert.Equal(
            ["bad", "matched"],
            Run(
                """
                class Mine < Error {}
                fun show(e: Error) { print(e) }
                show(Mine("bad"))
                match (Mine("x")) { Error e => print("matched") }
                """
            )
        );
        Assert.Contains("Superclass must be a class.", Error("class A < Math {}"));
    }

    // ---- Assertions ----

    [Theory]
    [InlineData("assert([1, 2] == [1, 3])", "Assertion failed: [1, 2] == [1, 3] is false.")]
    [InlineData("let n = 3\nassert(n * 2 > 10)", "Assertion failed: 6 > 10 is false.")]
    [InlineData("assert(\"x\" in [\"a\"])", "Assertion failed: \"x\" in [\"a\"] is false.")]
    [InlineData("assert(1 == 2, \"sums\")", "Assertion failed: sums")]
    [InlineData("assert(false)", "Assertion failed.")]
    [InlineData("assertThrows(() => 1)", "Assertion failed: nothing was thrown.")]
    [InlineData("assertThrows(() => 1, \"no\")", "Assertion failed: no")]
    [InlineData("assertThrows(3)", "assertThrows() needs a function with no parameters")]
    public void Failed_assertions_say_what_they_saw(string source, string expected) =>
        Assert.Contains(expected, Error(source));

    [Fact]
    public void Assertions_evaluate_each_side_once_and_assertThrows_gives_the_error()
    {
        Assert.Equal(
            ["1", "index", "mine"],
            Run(
                """
                let calls = 0
                fun next() { return ++calls }
                assert(next() == 1)
                print(calls)
                print(assertThrows(() => [1][5]).kind)
                print(assertThrows(() => { throw "mine" }))
                """
            )
        );
    }

    // ---- Patterns ----

    [Fact]
    public void Patterns_take_alternatives()
    {
        Assert.Equal(
            ["small", "small", "big", "text", "pair", "warm"],
            Run(
                """
                enum Color { Red, Orange, Blue }
                fun size(n) {
                    return match (n) {
                        1 | 2 => "small"
                        string _ | nil => "text"
                        [0, _]
                            | [_, 0] => "pair"
                        Color.Red | Color.Orange => "warm"
                        _ => "big"
                    }
                }
                print(size(1))
                print(size(2))
                print(size(3))
                print(size("a"))
                print(size([4, 0]))
                print(size(Color.Orange))
                """
            )
        );
        Assert.Contains(
            "A pattern with '|' can't bind a name",
            Error("match (1) { 1 | n => print(n) }")
        );
    }

    [Fact]
    public void Patterns_compare_with_numbers_and_strings()
    {
        Assert.Equal(
            ["A", "B", "low", "low", "none", "none", "edge", "many"],
            Run(
                """
                fun grade(n) {
                    return match (n) {
                        >= 90 => "A"
                        >= 75 if n != 76 => "B"
                        76 | > 1000 => "edge"
                        < -1 | <= 50 => "low"
                        _ => "none"
                    }
                }
                print(grade(95))
                print(grade(75))
                print(grade(50))
                print(grade(-5))
                print(grade("a"))
                print(grade(nil))
                print(grade(76))
                match (5) {
                    0 => print("zero")
                    > 1 => print("many")
                }
                """
            )
        );
        // A comparison carried over a line is still a comparison.
        Assert.Equal(["true"], Run("let a = 1\n    < 5\nprint(a)"));
        Assert.Contains(
            "Expect a number or string after '<' in a pattern.",
            Error("match (1) { < x => print(1) }")
        );
    }

    // ---- Order ----

    [Fact]
    public void Lists_are_ordered_item_by_item()
    {
        Assert.Equal(
            ["true true false true", "[[1, \"a\"], [1, \"b\"], [2, \"a\"]]", "[1, 9]"],
            Run(
                """
                print([1, 2] < [1, 3], [1] < [1, 0], [2] < [1, 9], [1, 2] <= [1, 2])
                let people = [[2, "a"], [1, "b"], [1, "a"]]
                print(people.sort(p => [p[0], p[1]]))
                print([[2, 0], [1, 9]].min())
                """
            )
        );
        Assert.Contains("a string and a number", Error("print([\"a\"] < [1])"));
        Assert.Contains("a list and a number", Error("print([1] < 1)"));
        Assert.Contains(
            "nested too deeply",
            Error("let a = []\na.add(a)\nlet b = []\nb.add(b)\nprint(a < b)")
        );
    }

    [Fact]
    public void Sorted_leaves_the_list_as_it_was()
    {
        Assert.Equal(
            ["[1, 2, 3] [3, 2, 1] [3, 2, 1]", "[3, 1, 2]"],
            Run(
                """
                let xs = [3, 1, 2]
                print(xs.sorted(), xs.sorted(x => -x), xs.sorted((a, b) => b - a))
                print(xs)
                """
            )
        );
    }

    // ---- Return hints ----

    [Theory]
    [InlineData(
        "fun f(): number {\n    return \"x\"\n}\nf()",
        "f() should return number, but returned a string.",
        2
    )]
    [InlineData(
        "let f = (x): string => x\nf(1)",
        "lambda() should return string, but returned a number.",
        1
    )]
    [InlineData(
        "class A {}\nclass B {\n  m(): A | string {\n    if (true) {\n      return 1 } } }\nB().m()",
        "m() should return A | string, but returned a number.",
        5
    )]
    public void Return_hints_are_checked(string source, string message, int line)
    {
        string errors = Error(source);
        Assert.Contains(message, errors);
        Assert.Contains($"[line {line}]", errors);
    }

    [Fact]
    public void Return_hints_take_what_fits_nil_and_local_classes()
    {
        Assert.Equal(
            ["1 nil nil P instance", "x"],
            Run(
                """
                fun f(): number { return 1 }
                fun g(): number { return nil }
                fun h(): number { }
                fun outer() {
                    class P {}
                    fun make(): P {
                        for (let i in [1]) { return P() }
                    }
                    return make()
                }
                print(f(), g(), h(), outer())
                fun any1(): any { return "x" }
                print(any1())
                """
            )
        );

        StringWriter output = new();
        SmoltLang smolt = new(output, output) { CheckHints = false };
        smolt.Run("fun f(): number { return \"x\" }\nprint(f())");
        Assert.Equal("x", output.ToString().Trim());
    }
}
