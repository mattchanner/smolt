using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ShopRules.Scripting;

namespace ShopRules.Tests;

/// <summary>Changing a shop's rules from the page: checked before going live, and the editor's help.</summary>
public class RulesEditingTests
{
    private static readonly object Ada = new
    {
        customer = "ada",
        lines = new[] { new { sku = "BK-DUNE", quantity = 1 } },
    };
    private static readonly object Lin = new
    {
        customer = "lin",
        lines = new[] { new { sku = "BEANS-HOUSE", quantity = 1 } },
    };

    [Theory]
    [InlineData("harbour-books", "pricing.smolt")]
    [InlineData("harbour-books", "approval.smolt")]
    [InlineData("harbour-books", "events.smolt")]
    [InlineData("harbour-books", "lib/loyalty.smolt")]
    [InlineData("kiln-coffee", "pricing.smolt")]
    [InlineData("kiln-coffee", "approval.smolt")]
    [InlineData("kiln-coffee", "events.smolt")]
    public async Task The_shipped_rules_pass_their_checks(string shop, string file)
    {
        using ShopApp app = new();
        string source = await app.CreateClient().GetStringAsync($"/shops/{shop}/rules/{file}");

        JsonElement result = await CheckAsync(app, shop, file, source);
        Assert.True(result.GetProperty("passed").GetBoolean(), result.ToString());
        Assert.Empty(result.GetProperty("problems").EnumerateArray());
        Assert.False(result.GetProperty("accepted").GetBoolean());
        Assert.All(result.GetProperty("tests").EnumerateArray(), t =>
            Assert.True(t.GetProperty("passed").GetBoolean())
        );
    }

    [Fact]
    public async Task A_helpers_check_runs_the_tests_of_the_files_that_import_it()
    {
        using ShopApp app = new();
        string source = await app.CreateClient()
            .GetStringAsync("/shops/harbour-books/rules/lib/loyalty.smolt");

        JsonElement result = await CheckAsync(app, "harbour-books", "lib/loyalty.smolt", source);
        Assert.Equal(
            ["lib/loyalty.smolt", "pricing.smolt"],
            result.GetProperty("tests").EnumerateArray().Select(t => t.Text("file")).Distinct()
        );
    }

    [Fact]
    public async Task A_version_that_passes_goes_live()
    {
        using ShopApp app = new();
        HttpResponseMessage response = await PutAsync(
            app,
            "kiln-coffee",
            "pricing.smolt",
            """
            fun discount(order: Order): number {
                order.reasons.add("everything is 7% off")
                return 7
            }

            fun testSeven() {
                assert(discount(Order("test", shop.customer("mo"), [])) == 7, "seven")
            }
            """
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(result.GetProperty("accepted").GetBoolean());
        Assert.Equal(
            "testSeven",
            Assert.Single(result.GetProperty("tests").EnumerateArray()).Text("name")
        );

        JsonElement quote = await app.QuoteAsync("kiln-coffee", Lin);
        Assert.Equal(7m, quote.Number("percent"));
        Assert.Contains(
            "everything is 7% off",
            await app.CreateClient().GetStringAsync("/shops/kiln-coffee/rules/pricing.smolt")
        );
    }

    [Fact]
    public async Task A_version_with_mistakes_is_refused_and_the_old_rules_keep_running()
    {
        using ShopApp app = new();
        string old = await app.CreateClient()
            .GetStringAsync("/shops/kiln-coffee/rules/pricing.smolt");

        HttpResponseMessage response = await PutAsync(
            app,
            "kiln-coffee",
            "pricing.smolt",
            "fun discount(order: Order): number {\n    return precent\n}\n\nlet x = (1 + )\n"
        );

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        JsonElement result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(result.GetProperty("accepted").GetBoolean());
        JsonElement problem = Assert.Single(result.GetProperty("problems").EnumerateArray());
        Assert.Equal("pricing.smolt", problem.Text("file"));
        Assert.Equal(5, problem.GetProperty("line").GetInt32());
        Assert.Equal("error", problem.Text("severity"));
        Assert.Empty(result.GetProperty("tests").EnumerateArray());

        // The old rules still price, and the file on disk is the old one.
        Assert.Equal(5m, (await app.QuoteAsync("kiln-coffee", Lin)).Number("percent"));
        Assert.Equal(
            old,
            await app.CreateClient().GetStringAsync("/shops/kiln-coffee/rules/pricing.smolt")
        );

        // Once it parses, the name it never declares is reported where it is.
        result = await (
            await PutAsync(
                app,
                "kiln-coffee",
                "pricing.smolt",
                "fun discount(order: Order): number {\n    return precent\n}\n"
            )
        ).Content.ReadFromJsonAsync<JsonElement>();
        problem = Assert.Single(result.GetProperty("problems").EnumerateArray());
        Assert.Equal(
            (2, 12),
            (problem.GetProperty("line").GetInt32(), problem.GetProperty("column").GetInt32())
        );
        Assert.Contains("precent", problem.Text("message"));
    }

    [Fact]
    public async Task A_version_whose_test_fails_is_refused()
    {
        using ShopApp app = new();
        HttpResponseMessage response = await PutAsync(
            app,
            "harbour-books",
            "approval.smolt",
            """
            fun approve(order: Order): Approval {
                return Approval(Decision.Approve, "")
            }

            fun testBigOrdersAreHeld() {
                let order = Order("test", shop.customer("alan"), [Line(shop.product("BK-TAOCP"), 6)])
                assert(approve(order).decision == Decision.Hold, "a big order is held")
            }

            fun testNeverEnds() {
                while (true) {}
            }
            """
        );

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        JsonElement result = await response.Content.ReadFromJsonAsync<JsonElement>();
        JsonElement[] problems = [.. result.GetProperty("problems").EnumerateArray()];
        Assert.Equal(2, problems.Length);
        Assert.Equal(
            "testBigOrdersAreHeld failed: Assertion failed: a big order is held",
            problems[0].Text("message")
        );
        Assert.Equal(7, problems[0].GetProperty("line").GetInt32());
        // A limit says where the script was: the loop.
        Assert.Equal(
            "testNeverEnds failed: The script took more than 200,000 steps.",
            problems[1].Text("message")
        );
        Assert.Equal(
            (11, 5),
            (
                problems[1].GetProperty("line").GetInt32(),
                problems[1].GetProperty("column").GetInt32()
            )
        );

        // The old approval still holds a big first order.
        JsonElement placed = await app.PlaceAsync(
            "harbour-books",
            new { customer = "alan", lines = new[] { new { sku = "BK-TAOCP", quantity = 1 } } }
        );
        Assert.Equal("Hold", placed.GetProperty("order").Text("decision"));
    }

    [Theory]
    [InlineData(
        "pricing.smolt",
        "fun price(order) {\n    return 5\n}\n",
        1,
        "The service calls discount(order): there's no top-level fun discount."
    )]
    [InlineData(
        "pricing.smolt",
        "fun discount(order, extra) {\n    return 5\n}\n",
        1,
        "The service calls discount(order): discount takes 2 parameters."
    )]
    [InlineData(
        "approval.smolt",
        "fun approve() {\n    return Approval(Decision.Approve, \"\")\n}\n",
        1,
        "The service calls approve(order): approve takes 0 parameters."
    )]
    public async Task A_version_without_what_the_service_calls_is_refused(
        string file,
        string source,
        int line,
        string message
    )
    {
        using ShopApp app = new();
        HttpResponseMessage response = await PutAsync(app, "kiln-coffee", file, source);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        JsonElement problem = Assert.Single(
            (await response.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("problems")
                .EnumerateArray()
        );
        Assert.Equal(message, problem.Text("message"));
        Assert.Equal(line, problem.GetProperty("line").GetInt32());
    }

    [Fact]
    public async Task A_helper_that_would_break_the_files_importing_it_is_refused()
    {
        using ShopApp app = new();
        HttpResponseMessage response = await PutAsync(
            app,
            "harbour-books",
            "lib/loyalty.smolt",
            "fun tierPercent(tier) {\n    return 1\n}\n"
        );

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        JsonElement result = await response.Content.ReadFromJsonAsync<JsonElement>();
        JsonElement problem = Assert.Single(result.GetProperty("problems").EnumerateArray());
        Assert.Equal("pricing.smolt", problem.Text("file"));
        Assert.Contains("yearsWithUs", problem.Text("message"));
        Assert.Equal(
            25m,
            (
                await app.QuoteAsync(
                    "harbour-books",
                    new
                    {
                        customer = "ada",
                        lines = new[] { new { sku = "BK-DUNE", quantity = 5 } },
                        code = "READMORE",
                    }
                )
            ).Number("percent")
        );
    }

    [Fact]
    public async Task Imports_outside_the_shop_are_refused()
    {
        using ShopApp app = new();
        HttpResponseMessage response = await PutAsync(
            app,
            "harbour-books",
            "pricing.smolt",
            "import \"../kiln-coffee/pricing.smolt\" as other\n\nfun discount(order) {\n    return 50\n}\n"
        );

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        JsonElement result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(result.GetProperty("problems").EnumerateArray(), p =>
            p.Text("message").Contains("is outside the folder scripts may import from")
        );
        Assert.Equal(15m, (await app.QuoteAsync("harbour-books", Ada)).Number("percent"));
    }

    [Fact]
    public async Task Warnings_dont_stop_a_version_going_live()
    {
        using ShopApp app = new();
        HttpResponseMessage response = await PutAsync(
            app,
            "kiln-coffee",
            "pricing.smolt",
            "let rate: number = \"ten\"\n\nfun discount(order) {\n    return 3\n}\n"
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement problem = Assert.Single(
            (await response.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("problems")
                .EnumerateArray()
        );
        Assert.Equal("warning", problem.Text("severity"));
        Assert.Equal(3m, (await app.QuoteAsync("kiln-coffee", Lin)).Number("percent"));
    }

    [Fact]
    public async Task A_check_saves_nothing()
    {
        using ShopApp app = new();
        JsonElement result = await CheckAsync(
            app,
            "kiln-coffee",
            "pricing.smolt",
            "fun discount(order) {\n    return 9\n}\n"
        );
        Assert.True(result.GetProperty("passed").GetBoolean());
        Assert.False(result.GetProperty("accepted").GetBoolean());
        Assert.Equal(5m, (await app.QuoteAsync("kiln-coffee", Lin)).Number("percent"));
    }

    [Fact]
    public async Task Unknown_shops_and_files_outside_the_rules_are_not_found()
    {
        using ShopApp app = new();
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await PutAsync(app, "nowhere", "pricing.smolt", "")).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.NotFound,
            (
                await PutAsync(app, "kiln-coffee", "..%2Fharbour-books%2Fpricing.smolt", "")
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await PutAsync(app, "kiln-coffee", "notes.txt", "")).StatusCode
        );
    }

    [Fact]
    public async Task Completion_knows_the_hosts_types_and_the_shop_module()
    {
        using ShopApp app = new();
        const string source = "fun discount(order: Order) {\n    order.\n}\n";
        JsonElement order = await HelpAsync(app, "complete", source, 2, 11);
        Assert.Equal(11, order.GetProperty("from").GetInt32());
        string[] members = Labels(order);
        Assert.Contains("customer", members);
        Assert.Contains("lines", members);
        Assert.Contains("reasons", members);

        string[] tiers = Labels(await HelpAsync(app, "complete", "let t = Tier.", 1, 14));
        Assert.Contains("Gold", tiers);
        Assert.Contains("Standard", tiers);

        JsonElement shop = await HelpAsync(app, "complete", "let c = shop.co", 1, 16);
        Assert.Equal(14, shop.GetProperty("from").GetInt32());
        Assert.Contains("codeIsLive", Labels(shop));
        Assert.Contains("customer", Labels(shop));
    }

    [Fact]
    public async Task Hover_and_signature_help_describe_the_shop_module()
    {
        using ShopApp app = new();
        const string source =
            "fun discount(order) {\n    shop.notify(\"orders\", )\n    return 0\n}\n";

        JsonElement hover = await HelpAsync(app, "hover", source, 2, 11);
        Assert.Contains("notify(to, message)", hover.Text("title"));
        Assert.Contains("Sends a message", hover.Text("documentation"));

        JsonElement help = await HelpAsync(app, "signature", source, 2, 27);
        Assert.Equal(
            "notify(to, message)",
            Assert.Single(help.GetProperty("signatures").EnumerateArray()).Text("label")
        );
        Assert.Equal(1, help.GetProperty("activeParameter").GetInt32());

        Assert.Equal(JsonValueKind.Null, (await HelpAsync(app, "hover", source, 3, 1)).ValueKind);
        Assert.Equal(
            JsonValueKind.Null,
            (await HelpAsync(app, "signature", source, 3, 5)).ValueKind
        );
    }

    [Fact]
    public async Task Orders_placed_at_once_get_different_numbers()
    {
        using ShopApp app = new();
        JsonElement[] placed = await Task.WhenAll(
            Enumerable.Range(0, 20).Select(_ => app.PlaceAsync("kiln-coffee", Lin))
        );
        Assert.Equal(20, placed.Select(p => p.GetProperty("order").Text("id")).Distinct().Count());
    }

    private static async Task<JsonElement> CheckAsync(
        ShopApp app,
        string shop,
        string file,
        string source
    )
    {
        HttpResponseMessage response = await app.CreateClient()
            .PostAsJsonAsync($"/shops/{shop}/rules/check", new { file, source });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> PutAsync(
        ShopApp app,
        string shop,
        string file,
        string source
    ) =>
        app.CreateClient()
            .PutAsync(
                $"/shops/{shop}/rules/{file}",
                new StringContent(source, Encoding.UTF8, "text/plain")
            );

    private static async Task<JsonElement> HelpAsync(
        ShopApp app,
        string what,
        string source,
        int line,
        int column
    )
    {
        HttpResponseMessage response = await app.CreateClient()
            .PostAsJsonAsync(
                $"/shops/kiln-coffee/rules/{what}",
                new
                {
                    file = RulesStore.Pricing,
                    source,
                    line,
                    column,
                }
            );
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string[] Labels(JsonElement completions) =>
        [.. completions.GetProperty("items").EnumerateArray().Select(i => i.Text("label"))];
}
