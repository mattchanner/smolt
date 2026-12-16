using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>"list&lt;Order&gt;" and "map&lt;string, number&gt;": the types of a collection's items in a hint.</summary>
public class ElementTypeHintTests
{
    private const string Order = """
        class Order {
            init(total) {
                self.total = total
            }
            describe() {
                return "order"
            }
        }

        """;

    private static (LanguageService Service, int Line, int Column) At(string marked)
    {
        marked = marked.Replace("\r\n", "\n");
        int index = marked.IndexOf('|');
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        return (LanguageService.Create(marked.Remove(index, 1)), line, column);
    }

    private static string[] Members(string marked)
    {
        var (service, line, column) = At(marked);
        return service.GetCompletions(line, column).Items.Select(i => i.Label).ToArray();
    }

    private static string[] Problems(string source)
    {
        LanguageService service = LanguageService.Create(source);
        return
        [
            .. service.Analysis.Diagnostics.Select(d => d.Message),
            .. service.GetNameDiagnostics().Select(d => d.Message),
        ];
    }

    [Fact]
    public void Hints_with_types_run_and_check_the_collection()
    {
        RunResult result = SmoltRunner.RunOnce(
            Order
                + """
                fun total(orders: list<Order>): number {
                    return orders.map(o => o.total).sum()
                }
                let grid: list<list<number>> = [[1, 2]]
                let ages: map<string, number> = { ada: 36 }
                let first = (xs: list<number>): number | nil => xs[0]
                print(total([Order(2), Order(3)]), grid, ages, first([4]))
                total("no")
                """
        );

        Assert.Equal(["5 [[1, 2]] Map {\"ada\": 36} 4"], result.Output);
        Assert.Contains("total(orders: list<Order>) was given a string.", result.Errors);
    }

    [Theory]
    [InlineData("let x: number<string> = 1", "'number' takes no types in '<>'")]
    [InlineData("let x: map<string> = {}", "'map' takes 2 types in '<>'.")]
    [InlineData("let x: list<number, string> = []", "'list' takes 1 type in '<>'.")]
    public void A_wrong_number_of_types_is_a_syntax_error(string source, string message)
    {
        Assert.Contains(message, SmoltRunner.RunOnce(source).Errors);
    }

    [Fact]
    public void A_loop_over_a_hinted_list_completes_the_items_members()
    {
        Assert.Contains(
            "describe",
            Members(Order + "fun f(orders: list<Order>) {\n    for (let o in orders) o.|\n}")
        );
    }

    [Fact]
    public void An_index_into_a_hinted_list_or_map_completes_the_items_members()
    {
        Assert.Contains(
            "describe",
            Members(Order + "fun f(orders: list<Order>) {\n    orders[0].|\n}")
        );
        Assert.Contains(
            "describe",
            Members(Order + "fun f(byId: map<string, Order>) {\n    byId[\"a\"].|\n}")
        );
    }

    [Fact]
    public void A_loop_over_a_map_types_its_keys_and_values()
    {
        string source =
            Order
            + "fun f(byId: map<string, Order>) {\n    for (let id, o in byId) {\n        o.|\n    }\n}";
        Assert.Contains("describe", Members(source));
        Assert.Contains(
            "chars",
            Members(Order + "fun f(byId: map<string, Order>) {\n    for (let id in byId) id.|\n}")
        );
    }

    [Fact]
    public void A_loop_over_a_list_literal_types_its_variable()
    {
        Assert.Contains(
            "describe",
            Members(Order + "for (let o in [Order(1), Order(2)]) {\n    o.|\n}")
        );
    }

    [Fact]
    public void A_type_inside_the_angles_must_be_a_type()
    {
        Assert.Equal(["'Ordr' isn't declared anywhere."], Problems("fun f(xs: list<Ordr>) {}"));
        Assert.Empty(Problems(Order + "fun f(xs: map<string, list<Order>>) {}"));
    }

    [Fact]
    public void The_formatter_writes_the_angles_without_spaces()
    {
        string source =
            "fun f(xs: map<string, list<number>>, ys: set<string> | nil): list<number> {\n    return [a < b, c > d]\n}\n";
        Assert.Equal(source, Formatter.Format(source));
    }
}
