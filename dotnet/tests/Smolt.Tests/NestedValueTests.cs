namespace Smolt.Tests;

/// <summary>
/// Values that hold themselves, or nest deeper than calls may go: printing, comparing, hashing,
/// JSON and handing them to .NET give a value or an error, never a stack overflow that ends the
/// process.
/// </summary>
public class NestedValueTests
{
    private static string[] Output(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private const string Deep = """
        fun nest(depth) {
            let x = []
            for (let i in range(depth)) {
                x = [x]
            }
            return x
        }
        """;

    [Fact]
    public void A_list_that_holds_itself_prints_the_repeat_as_dots()
    {
        Assert.Equal(
            ["[1, [...]]", "[1, [...]]", "a: [1, [...]]"],
            Output(
                """
                let a = [1]
                a.add(a)
                print(a)
                print(str(a))
                print("a: ${a}")
                """
            )
        );
    }

    [Fact]
    public void A_map_that_holds_itself_prints_the_repeat_as_dots()
    {
        Assert.Equal(
            ["Map {\"n\": 1, \"me\": Map {...}}"],
            Output(
                """
                let m = { n: 1 }
                m["me"] = m
                print(m)
                """
            )
        );
    }

    [Fact]
    public void A_data_instance_inside_itself_prints_the_repeat_as_dots()
    {
        Assert.Equal(
            ["Box(items: [Box(...)])"],
            Output(
                """
                data class Box(items)
                let items = []
                let box = Box(items)
                items.add(box)
                print(box)
                """
            )
        );
    }

    [Fact]
    public void A_value_held_twice_is_printed_in_full_each_time()
    {
        Assert.Equal(
            ["[[1], [1]]"],
            Output(
                """
                let x = [1]
                print([x, x])
                """
            )
        );
    }

    [Fact]
    public void A_value_that_holds_itself_can_be_a_set_item_and_a_map_key()
    {
        Assert.Equal(
            ["1", "true", "2"],
            Output(
                """
                let a = [1]
                a.add(a)
                let s = Set([a])
                print(s.count)
                print(a in s)
                let m = Map()
                m[a] = 2
                print(m[a])
                """
            )
        );
    }

    [Fact]
    public void Comparing_two_values_that_hold_themselves_is_an_error()
    {
        Assert.Equal(
            ["true", "The value is nested too deeply to compare."],
            Output(
                """
                let a = [1]
                a.add(a)
                let b = [1]
                b.add(b)
                print(a == a)
                try {
                    print(a == b)
                } catch (e) {
                    print(e.message)
                }
                """
            )
        );
    }

    [Fact]
    public void Values_nested_as_deep_as_calls_go_still_work()
    {
        Assert.Equal(
            ["10002", "true", "1"],
            Output(
                Deep
                    + """

                    let x = nest(5000)
                    print(str(x).length)
                    print(x == nest(5000))
                    print(Set([x]).count)
                    """
            )
        );
    }

    [Fact]
    public void Values_nested_deeper_than_calls_go_are_errors()
    {
        Assert.Equal(
            [
                "The value is nested too deeply to print.",
                "The value is nested too deeply to compare.",
                "1",
            ],
            Output(
                Deep
                    + """

                    let x = nest(20000)
                    try {
                        print(x)
                    } catch (e) {
                        print(e.message)
                    }
                    try {
                        print(x == nest(20000))
                    } catch (e) {
                        print(e.message)
                    }
                    print(Set([x]).count)
                    """
            )
        );
    }

    [Fact]
    public void Json_is_written_at_most_a_thousand_levels_deep()
    {
        Assert.Equal(
            ["2000", "The value is nested too deeply to write as JSON."],
            Output(
                Deep
                    + """

                    print(Json.stringify(nest(999)).length)
                    try {
                        Json.stringify(nest(1000))
                    } catch (e) {
                        print(e.message)
                    }
                    """
            )
        );
    }

    [Fact]
    public void Deep_values_in_place_are_errors_on_the_smaller_stack()
    {
        StringWriter output = new(),
            errors = new();
        SmoltLang smolt = new(output, errors) { RunInPlace = true };

        smolt.Run(
            Deep
                + """

                let x = nest(5000)
                for (let job in [() => str(x), () => x == nest(5000), () => Json.stringify(x)]) {
                    try {
                        job()
                    } catch (e) {
                        print(e.message)
                    }
                }
                print(Set([x]).count)
                print(str(nest(100)).length)
                """
        );

        Assert.Equal("", errors.ToString());
        Assert.Equal(
            [
                "The value is nested too deeply to print.",
                "The value is nested too deeply to compare.",
                "The value is nested too deeply to write as JSON.",
                "1",
                "202",
            ],
            output.ToString().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries)
        );
    }

    [Fact]
    public void Printing_a_deep_value_from_the_host_is_an_error()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.Run(Deep + "\nlet x = nest(100000)");

        object? x = smolt.GetGlobal("x");
        Assert.NotNull(x);
        var error = Assert.ThrowsAny<Exception>(() => x.ToString());
        Assert.Contains("nested too deeply to print", error.Message);
    }

    [Fact]
    public void A_snapshot_of_a_deep_value_stops_at_its_depth()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.Run(Deep + "\nlet x = nest(100000)");

        VariableNode node = smolt.InspectGlobals().Single(v => v.Name == "x");
        int levels = 1;
        while (node.Children.Count > 0)
        {
            node = node.Children.Single();
            levels++;
        }

        Assert.Equal(VariableNode.MaxDepth + 1, levels);
        Assert.StartsWith("[[[", node.Value);
    }

    public record Node(string Name, List<Node> Children);

    [Fact]
    public void A_map_that_holds_itself_given_to_a_host_record_is_an_error()
    {
        StringWriter output = new(),
            errors = new();
        SmoltLang smolt = new(output, errors);
        smolt.SetGlobal("names", (Node node) => node.Name);

        smolt.Run(
            """
            let m = { name: "root", children: [] }
            m.children.add(m)
            try {
                print(names(m))
            } catch (e) {
                print(e.message)
            }
            """
        );

        Assert.Equal("", errors.ToString());
        Assert.Contains("nested too deeply to pass to .NET", output.ToString());
    }

    [Fact]
    public void A_host_array_that_holds_itself_is_an_error()
    {
        object[] loop = new object[1];
        loop[0] = loop;
        StringWriter output = new(),
            errors = new();
        SmoltLang smolt = new(output, errors);
        smolt.SetGlobal("loop", () => loop);

        smolt.Run(
            """
            try {
                print(loop())
            } catch (e) {
                print(e.message)
            }
            """
        );

        Assert.Equal("", errors.ToString());
        Assert.Equal("The value is nested too deeply to take from .NET.", output.ToString().Trim());
    }
}
