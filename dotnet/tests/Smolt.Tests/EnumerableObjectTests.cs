using System.Collections;

namespace Smolt.Tests;

/// <summary>
/// A .NET object that holds items but has methods of its own, such as HttpClient's headers,
/// stays an object: its methods can be called, a for loop goes through its items and toList()
/// copies them. Plain sequences are still copied as lists.
/// </summary>
public class EnumerableObjectTests
{
    public sealed class Basket : IEnumerable<string>
    {
        private readonly List<string> items = ["tea"];

        public void Add(string item) => items.Add(item);

        public int Size => items.Count;

        public IEnumerator<string> GetEnumerator() => items.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public sealed class Shelf
    {
        public IEnumerable<int> Numbers { get; } = Enumerable.Range(1, 3).Select(n => n * 2);

        public Queue<string> Waiting { get; } = new(["a", "b"]);
    }

    private static string[] Output(string source, object global)
    {
        SmoltRunner runner = new();
        runner.Smolt.SetGlobal("it", global);
        RunResult result = runner.Run(source);
        Assert.False(result.HasError, result.Errors);
        return result.Output;
    }

    [Fact]
    public void An_object_with_methods_of_its_own_stays_an_object()
    {
        Basket basket = new();
        Assert.Equal(
            ["object", "2", "tea", "jam", "[\"tea\", \"jam\"]"],
            Output(
                """
                print(type(it))
                it.add("jam")
                print(it.size)
                for (let item in it) print(item)
                print(it.toList())
                """,
                basket
            )
        );
        Assert.Equal(["tea", "jam"], basket.ToList());
    }

    [Fact]
    public void Sequences_and_collections_are_still_copied_as_lists()
    {
        Assert.Equal(
            ["list", "[2, 4, 6]", "list", "[\"a\", \"b\"]"],
            Output(
                "print(type(it.numbers))\nprint(it.numbers)\nprint(type(it.waiting))\nprint(it.waiting)",
                new Shelf()
            )
        );
    }

    [Fact]
    public void Headers_of_an_http_client_can_be_added_to()
    {
        HttpClient client = new();
        Assert.Equal(
            ["X-Test 1"],
            Output(
                """
                it.defaultRequestHeaders.add("X-Test", "1")
                for (let h in it.defaultRequestHeaders) print(h.key, h.value.join(","))
                """,
                client
            )
        );
        Assert.Equal("1", client.DefaultRequestHeaders.GetValues("X-Test").Single());
    }
}
