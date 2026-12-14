namespace Smolt.Tests;

/// <summary>Instances compared by their class's equals(other) and hashed by its hash().</summary>
public class InstanceEqualityTests
{
    private const string Point = """
        class Point {
            init(x, y) {
                self.x = x
                self.y = y
            }
            equals(other) { return other is Point and self.x == other.x and self.y == other.y }
            hash() { return self.x * 31 + self.y }
        }

        """;

    private static RunResult Run(string source) => SmoltRunner.RunOnce(Point + source);

    [Fact]
    public void Equal_and_not_equal_use_equals()
    {
        RunResult result = Run(
            """
            print(Point(1, 2) == Point(1, 2), Point(1, 2) != Point(1, 2))
            print(Point(1, 2) == Point(2, 1), Point(1, 2) == 3)
            """
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["true false", "false false"], result.Output);
    }

    [Fact]
    public void Lists_sets_and_maps_use_equals_and_hash()
    {
        RunResult result = Run(
            """
            print(Point(1, 2) in [Point(0, 0), Point(1, 2)])
            print([Point(3, 4)].indexOf(Point(3, 4)))
            print(Set([Point(1, 2), Point(1, 2), Point(2, 1)]).count())
            let names = Map()
            names[Point(0, 0)] = "origin"
            print(names[Point(0, 0)])
            print([Point(1, 2)] == [Point(1, 2)])
            """
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["true", "0", "2", "origin", "true"], result.Output);
    }

    [Fact]
    public void Without_equals_instances_compare_by_identity()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Box { }
            let b = Box()
            print(b == b, Box() == Box(), Set([Box(), Box(), b, b]).count())
            """
        );

        Assert.Equal(["true false 3"], result.Output);
    }

    [Fact]
    public void A_subclass_inherits_them()
    {
        RunResult result = Run(
            """
            class Pixel < Point { }
            print(Pixel(1, 1) == Pixel(1, 1), Set([Pixel(1, 1), Pixel(1, 1)]).count())
            """
        );

        Assert.Equal(["true 1"], result.Output);
    }

    [Fact]
    public void Equals_without_hash_cant_be_a_set_item_or_map_key()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Tag {
                init(name) { self.name = name }
                equals(other) { return self.name == other.name }
            }
            print(Tag("a") == Tag("a"))
            Set([Tag("a")])
            """
        );

        Assert.Equal(["true"], result.Output);
        Assert.Contains(
            "Tag has equals() but no hash(), so it can't be a set item or map key.",
            result.Errors
        );
    }

    [Fact]
    public void Hash_must_return_a_number()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Tag {
                equals(other) { return true }
                hash() { return "h" }
            }
            Set([Tag()])
            """
        );

        Assert.Contains("Tag.hash() must return a number, not string.", result.Errors);
    }
}
