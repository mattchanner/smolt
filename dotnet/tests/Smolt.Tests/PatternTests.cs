namespace Smolt.Tests;

/// <summary>Destructuring with "let [a, b] = ..." and in for-in loops, and the match statement.</summary>
public class PatternTests
{
    [Fact]
    public void Let_unpacks_a_list_into_variables_globally_and_locally()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let [a, b] = [1, 2];
            print(a + b);
            fun swap(pair) { let [x, y] = pair; return [y, x]; }
            print(swap(["l", "r"]));
            let [first, [second, _]] = [1, [2, 3]];
            print(second);
            """
        );

        Assert.Equal(["3", "[\"r\", \"l\"]", "2"], result.Output);
        Assert.False(result.HasError, result.Errors);
    }

    [Fact]
    public void Unpacking_the_wrong_shape_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce("let [a, b] = [1, 2, 3];");
        Assert.True(result.HasRuntimeError);
        Assert.Contains("Expected a list of 2 items to unpack but got 3", result.Errors);

        result = SmoltRunner.RunOnce("let [a] = 5;");
        Assert.Contains("Expected a list of 1 item to unpack but got a number", result.Errors);
    }

    [Fact]
    public void For_in_unpacks_map_entries()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let ages = Map([["ada", 36], ["alan", 41]]);
            for (let [name, age] in ages.entries()) print("${name} is ${age}");
            """
        );

        Assert.Equal(["ada is 36", "alan is 41"], result.Output);
        Assert.False(result.HasError, result.Errors);
    }

    [Fact]
    public void Match_runs_the_first_arm_that_matches()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun describe(x) {
                match (x) {
                    0 => return "zero";
                    -1 => return "minus one";
                    "hi" => return "greeting";
                    nil => return "nothing";
                    [a, b] => return "pair of ${a} and ${b}";
                    [] => return "empty list";
                    n if n > 100 => return "big";
                    _ => return "other";
                }
            }
            for (let v in [0, -1, "hi", nil, [1, 2], [], 500, 7]) print(describe(v));
            """
        );

        Assert.Equal(
            [
                "zero",
                "minus one",
                "greeting",
                "nothing",
                "pair of 1 and 2",
                "empty list",
                "big",
                "other",
            ],
            result.Output
        );
        Assert.False(result.HasError, result.Errors);
    }

    [Fact]
    public void Class_patterns_match_instances_of_the_class_or_its_subclasses()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Shape {}
            class Circle < Shape { init(r) { self.r = r; } }
            class Square < Shape { init(s) { self.s = s; } }
            fun area(shape) {
                match (shape) {
                    Circle c => print(3 * c.r * c.r);
                    Square sq => print(sq.s * sq.s);
                    Shape _ => print("some shape");
                    _ => print("not a shape");
                }
            }
            area(Circle(2)); area(Square(3)); area(Shape()); area(5);
            """
        );

        Assert.Equal(["12", "9", "some shape", "not a shape"], result.Output);
        Assert.False(result.HasError, result.Errors);
    }

    [Fact]
    public void No_matching_arm_does_nothing_and_arms_can_be_blocks()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            match (3) { 1 => print("one"); }
            match ([1, [2, 3]]) {
                [a, [b, c]] => { let sum = a + b + c; print(sum); }
            }
            print("done");
            """
        );

        Assert.Equal(["6", "done"], result.Output);
    }

    [Fact]
    public void Break_and_continue_in_an_arm_reach_the_loop()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            for (let i in range(10)) {
                match (i) {
                    1 => continue;
                    3 => break;
                    _ => print(i);
                }
            }
            """
        );

        Assert.Equal(["0", "2"], result.Output);
    }

    [Fact]
    public void Bindings_are_scoped_to_their_arm()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            match (1) { x => print(x); }
            print(x);
            """
        );

        Assert.Equal(["1"], result.Output);
        Assert.Contains("Undefined variable 'x'", result.Errors);
    }

    [Fact]
    public void A_class_pattern_needs_a_class()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let notAClass = 1;
            match (2) { notAClass x => print(x); }
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("'notAClass' is not a class", result.Errors);
    }

    [Fact]
    public void A_missing_arrow_is_reported_and_the_other_arms_kept()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            match (1) {
                0 print("zero");
                1 => print("one");
            }
            """
        );

        Assert.True(result.HasError);
        Assert.Contains("Expect '=>' after the pattern", result.Errors);
    }
}
