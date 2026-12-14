namespace Smolt.Tests;

/// <summary>An instance's printed form comes from its class's toString().</summary>
public class ToStringTests
{
    private const string Point = """
        class Point {
            init(x, y) {
                self.x = x
                self.y = y
            }
            toString() { return "(${self.x}, ${self.y})" }
        }

        """;

    [Fact]
    public void Print_str_interpolation_and_plus_use_it()
    {
        RunResult result = SmoltRunner.RunOnce(
            Point
                + """
                let p = Point(1, 2)
                print(p)
                print(str(p).length())
                print("at ${p}")
                print("at " + p)
                """
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["(1, 2)", "6", "at (1, 2)", "at (1, 2)"], result.Output);
    }

    [Fact]
    public void Collections_print_their_instances_with_it()
    {
        RunResult result = SmoltRunner.RunOnce(
            Point
                + """
                print([Point(1, 2), Point(3, 4)])
                print({ start: Point(0, 0) })
                print([Point(1, 2)].join("; "))
                """
        );

        Assert.Equal(["[(1, 2), (3, 4)]", "Map {\"start\": (0, 0)}", "(1, 2)"], result.Output);
    }

    [Fact]
    public void A_subclass_inherits_it_and_may_call_base()
    {
        RunResult result = SmoltRunner.RunOnce(
            Point
                + """
                class Named < Point {
                    init(name, x, y) {
                        base.init(x, y)
                        self.name = name
                    }
                    toString() { return self.name + base.toString() }
                }
                class Plain < Point { }
                print(Named("A", 1, 2))
                print(Plain(5, 6))
                """
        );

        Assert.Equal(["A(1, 2)", "(5, 6)"], result.Output);
    }

    [Fact]
    public void Without_it_an_instance_prints_as_before()
    {
        Assert.Equal(["Box instance"], SmoltRunner.RunOnce("class Box { }\nprint(Box())").Output);
    }

    [Fact]
    public void It_must_return_a_string()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Odd { toString() { return 3 } }
            print(Odd())
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Odd.toString() must return a string, not number.", result.Errors);
        Assert.Contains("[line 2]", result.Errors);
    }

    [Fact]
    public void An_error_in_it_is_an_error_where_it_happened_and_can_be_caught()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Bad { toString() { throw "no text" } }
            try {
                print("x" + Bad())
            } catch (e) {
                print("caught " + e)
            }
            print(Bad())
            """
        );

        Assert.Equal(["caught no text"], result.Output);
        Assert.True(result.HasRuntimeError);
        Assert.Contains("no text\n[line 1]", result.Errors);
    }

    [Fact]
    public void A_toString_with_a_required_parameter_is_not_used()
    {
        Assert.Equal(
            ["Box instance"],
            SmoltRunner
                .RunOnce("class Box { toString(x) { return \"never\" } }\nprint(Box())")
                .Output
        );
    }

    [Fact]
    public void The_debugger_shows_fields_without_running_it()
    {
        SmoltRunner runner = new();
        runner.Run(
            """
            class Loud {
                toString() {
                    print("ran")
                    return "loud"
                }
            }
            let items = [Loud()]
            """
        );

        Assert.Equal(
            "[Loud instance]",
            runner.Smolt.InspectGlobals().Single(v => v.Name == "items").Value
        );
    }
}
