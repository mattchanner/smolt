using System.Diagnostics;
using System.Net.Http.Json;
using ShopRules.Scripting;
using Smolt;
using Xunit.Abstractions;

namespace ShopRules.Tests;

/// <summary>
/// What a warm quote costs, and where the time goes: the whole request, ShopScripts (borrowing
/// from the pool and calling), and a call on a SmoltLang already set up. The numbers are written
/// to the test output (dotnet test --logger "console;verbosity=detailed") and recorded in
/// docs/plans/host-showcase.md; the assertion only catches something badly wrong.
/// </summary>
public class QuoteTimingTests(ITestOutputHelper output)
{
    private const int Rounds = 2000;

    [Fact]
    public async Task A_warm_quote_is_quick()
    {
        using ShopApp app = new();
        Shop shop = app.Shop("harbour-books");
        HttpClient client = app.CreateClient();
        var request = new
        {
            customer = "ada",
            lines = new[]
            {
                new { sku = "BK-DUNE", quantity = 5 },
                new { sku = "BK-SICP", quantity = 1 },
            },
            code = "READMORE",
        };
        Order NewOrder() =>
            new(
                "quote",
                shop.Customers["ada"],
                [new Line(shop.Products["BK-DUNE"], 5), new Line(shop.Products["BK-SICP"], 1)],
                "READMORE"
            );

        double http = await Time(async () =>
            (
                await client.PostAsJsonAsync("/shops/harbour-books/quote", request)
            ).EnsureSuccessStatusCode()
        );
        double scripts = await Time(async () =>
            Assert.Null(await app.Scripts.PriceAsync(shop, NewOrder(), CancellationToken.None))
        );

        SmoltLang smolt = app.Scripts.Create(shop, RulesStore.Pricing);
        await smolt.RunAsync(
            SmoltLang.Compile(
                app.Rules.Read(shop, RulesStore.Pricing)!,
                app.Rules.PathOf(shop, RulesStore.Pricing)
            )
        );
        double callAsync = await Time(async () =>
            await smolt.CallAsync("discount", CancellationToken.None, NewOrder())
        );
        double call = await Time(() =>
        {
            smolt.Call("discount", NewOrder());
            return Task.CompletedTask;
        });

        // The same call to a function that does nothing: the cost of calling in, apart from the rule.
        await smolt.RunAsync(SmoltLang.Compile("fun nothing(order) {\n    return 0\n}\n"));
        double nothing = await Time(() =>
        {
            smolt.Call("nothing", NewOrder());
            return Task.CompletedTask;
        });

        output.WriteLine($"HTTP quote (in-memory TestServer): {http:F1} µs");
        output.WriteLine($"ShopScripts.PriceAsync (pool + CallAsync): {scripts:F1} µs");
        output.WriteLine($"SmoltLang.CallAsync on a set-up SmoltLang: {callAsync:F1} µs");
        output.WriteLine($"SmoltLang.Call on a set-up SmoltLang: {call:F1} µs");
        output.WriteLine($"SmoltLang.Call of a function that does nothing: {nothing:F1} µs");
        Assert.True(http < 50_000, $"A quote took {http:F0} µs.");
    }

    /// <summary>The mean time of one round, in microseconds, after a warm-up.</summary>
    private static async Task<double> Time(Func<Task> round)
    {
        for (int i = 0; i < Rounds / 10; i++)
            await round();

        Stopwatch watch = Stopwatch.StartNew();
        for (int i = 0; i < Rounds; i++)
            await round();
        return watch.Elapsed.TotalMicroseconds / Rounds;
    }
}
