using Smolt.Modules;

namespace Smolt.Tests;

/// <summary>
/// A host object's members read, set and called through reflection at first and compiled
/// delegates after: each test uses its members several times, so both are covered. What they
/// throw reaches the script as it would from a method, and the cases reflection still handles (a
/// struct, a left-out optional argument, an overload) behave as before.
/// </summary>
public class HostMemberInvokerTests
{
    public sealed class Gauge
    {
        private int level = 3;

        public int Level
        {
            get => level;
            set =>
                level =
                    value >= 0
                        ? value
                        : throw new ArgumentOutOfRangeException(
                            nameof(value),
                            "A level can't be below 0."
                        );
        }

        public int Broken => throw new InvalidOperationException("No reading.");

        public int Refused => throw new ScriptError("The gauge is off.");

        public string? Label { get; set; }

        public int Raise(int by = 1) => level += by;

        public string Describe(int number) => $"int {number}";

        public string Describe(string text) => $"string {text}";

        public void Reset() => level = 0;

        public static Gauge Make(int level) => new() { Level = level };
    }

    public struct Counter
    {
        public int Count { get; set; }

        public void Add(int amount) => Count += amount;
    }

    private static string[] Output(string source)
    {
        RunResult result = Host().Run(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private static string Error(string source)
    {
        RunResult result = Host().Run(source);
        Assert.True(result.HasRuntimeError, string.Join("\n", result.Output));
        return result.Errors;
    }

    private static SmoltRunner Host()
    {
        SmoltRunner runner = new();
        runner.Smolt.AddType<Gauge>();
        runner.Smolt.AddType<Counter>();
        runner.Smolt.SetGlobal("gauge", new Gauge());
        return runner;
    }

    [Fact]
    public void Properties_and_methods_read_set_and_call_the_object()
    {
        string[] once = ["3", "7", "8", "10", "0", "nil", "on", "5"];
        Assert.Equal(
            [.. once, .. once, .. once],
            Output(
                """
                for (let i in range(3)) {
                    gauge.level = 3
                    gauge.label = nil
                    print(gauge.level)
                    gauge.level = 7
                    print(gauge.level)
                    print(gauge.raise())
                    print(gauge.raise(2))
                    gauge.reset()
                    print(gauge.level)
                    print(gauge.label)
                    gauge.label = "on"
                    print(gauge.label)
                    print(Gauge.make(5).level)
                }
                """
            )
        );
    }

    [Fact]
    public void An_overload_is_still_chosen_by_its_arguments()
    {
        Assert.Equal(
            ["int 2", "string two", "int 2", "string two", "int 2", "string two"],
            Output(
                """
                for (let i in range(3)) {
                    print(gauge.describe(2))
                    print(gauge.describe("two"))
                }
                """
            )
        );
    }

    [Fact]
    public void What_a_getter_throws_reaches_the_script_with_its_message()
    {
        Assert.Contains("Gauge.broken failed: No reading.", Error("print(gauge.broken)"));
        Assert.Contains("The gauge is off.", Error("print(gauge.refused)"));
        Assert.Equal(
            Enumerable.Repeat("caught Gauge.broken failed: No reading.", 3),
            Output(
                """
                for (let i in range(3)) {
                    try { print(gauge.broken) } catch (e) { print("caught ${e}") }
                }
                """
            )
        );
    }

    [Fact]
    public void What_a_setter_throws_reaches_the_script_with_its_message()
    {
        Assert.Contains("Gauge.level failed: A level can't be below 0.", Error("gauge.level = -1"));
        Assert.Equal(
            Enumerable.Repeat(
                "caught Gauge.level failed: A level can't be below 0. (Parameter 'value')",
                3
            ),
            Output(
                """
                for (let i in range(3)) {
                    try { gauge.level = -1 } catch (e) { print("caught ${e}") }
                }
                """
            )
        );
    }

    [Fact]
    public void A_struct_is_changed_in_place()
    {
        Assert.Equal(
            ["5", "7", "5", "7", "5", "7"],
            Output(
                """
                for (let i in range(3)) {
                    let c = Counter()
                    c.count = 5
                    print(c.count)
                    c.add(2)
                    print(c.count)
                }
                """
            )
        );
    }
}
