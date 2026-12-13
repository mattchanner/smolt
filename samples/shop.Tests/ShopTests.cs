using System.Net;
using System.Text.Json;
using ShopRules.Scripting;
using Smolt;
using Smolt.Tooling;

namespace ShopRules.Tests;

public class ShopTests
{
    [Fact]
    public async Task Each_shop_prices_with_its_own_rules()
    {
        using ShopApp app = new();

        // Harbour Books: 10% for Gold, 5% for ten years with us, 5% for five books, 10% for the
        // code: 30%, held to the shop's limit of 25%.
        JsonElement books = await app.QuoteAsync(
            "harbour-books",
            new
            {
                customer = "ada",
                lines = new[] { new { sku = "BK-DUNE", quantity = 5 } },
                code = "READMORE",
            }
        );
        Assert.Equal(49.95m, books.Number("total"));
        Assert.Equal(25m, books.Number("percent"));
        Assert.Equal(12.49m, books.Number("discount"));
        Assert.Equal(37.46m, books.Number("pays"));
        Assert.Equal(
            [
                "Gold member: 10%",
                $"{DateTime.Today.Year - 2016 - (DateTime.Today < new DateTime(DateTime.Today.Year, 3, 1) ? 1 : 0)} years with us",
                "5 books",
                "code READMORE",
            ],
            books.Strings("reasons")
        );
        Assert.Empty(books.GetProperty("problems").EnumerateArray());

        // Kiln Coffee: Gold is only 5% there, and four bags of beans earn 10%.
        JsonElement coffee = await app.QuoteAsync(
            "kiln-coffee",
            new { customer = "lin", lines = new[] { new { sku = "BEANS-HOUSE", quantity = 12 } } }
        );
        Assert.Equal(15m, coffee.Number("percent"));
        Assert.Equal(["Gold: 5%", "12 bags of beans"], coffee.Strings("reasons"));
    }

    [Fact]
    public async Task Placing_an_order_prices_it_decides_it_and_runs_the_shops_handlers()
    {
        using ShopApp app = new();

        // A first order over 150 is held at Harbour Books, and its handler tags it and tells the shop.
        JsonElement held = (
            await app.PlaceAsync(
                "harbour-books",
                new { customer = "alan", lines = new[] { new { sku = "BK-TAOCP", quantity = 1 } } }
            )
        ).GetProperty("order");
        Assert.Equal("Hold", held.Text("decision"));
        Assert.Equal("a first order over 150 GBP", held.Text("decisionReason"));
        Assert.Equal(["check", "computing"], held.Strings("tags"));
        Assert.Contains(app.Shop("harbour-books").Notifications, n =>
            n.To == "orders" && n.Message == "HA-1003 is held: a first order over 150 GBP"
        );

        // Kiln approves the same sort of first order, and welcomes the customer.
        JsonElement approved = (
            await app.PlaceAsync(
                "kiln-coffee",
                new
                {
                    customer = "sam",
                    lines = new[] { new { sku = "BEANS-ETHIOPIA", quantity = 2 } },
                }
            )
        ).GetProperty("order");
        Assert.Equal("Approve", approved.Text("decision"));
        Assert.Equal(2m, approved.Number("percent"));
        Assert.Equal(["first-order"], approved.Strings("tags"));
        Assert.Contains(app.Shop("kiln-coffee").Notifications, n =>
            n.To == "sam@example.com" && n.Message == "Welcome to Kiln, Sam Okafor!"
        );
        Assert.Equal(2, app.Shop("kiln-coffee").Orders.Count);
    }

    [Theory]
    [InlineData(
        "fun discount(order) {\n    while (true) {}\n}\n",
        "The script took more than 200,000 steps."
    )]
    [InlineData(
        "fun deeper(n) {\n    return deeper(n + 1)\n}\n\nfun discount(order) {\n    return deeper(0)\n}\n",
        "Stack overflow."
    )]
    [InlineData(
        "fun discount(order) {\n    while (true) print(\"spam\")\n}\n",
        "The script wrote more than 20,000 characters."
    )]
    [InlineData(
        "fun discount(order) {\n    return \"lots\"\n}\n",
        "discount(order) returned the string \"lots\", not a percentage."
    )]
    public async Task Pricing_that_fails_gives_no_discount_and_the_service_carries_on(
        string rules,
        string message
    )
    {
        using ShopApp app = new();
        app.Replace("harbour-books", RulesStore.Pricing, rules);
        var order = new
        {
            customer = "ada",
            lines = new[] { new { sku = "BK-DUNE", quantity = 1 } },
        };

        for (int i = 0; i < 2; i++)
        {
            JsonElement quote = await app.QuoteAsync("harbour-books", order);
            Assert.Equal(0m, quote.Number("percent"));
            Assert.Equal(["no discount: the pricing rules failed"], quote.Strings("reasons"));
            JsonElement problem = Assert.Single(quote.GetProperty("problems").EnumerateArray());
            Assert.Equal("pricing.smolt", problem.Text("file"));
            Assert.Equal(message, problem.Text("message"));
        }

        Assert.Equal(message, app.Shop("harbour-books").Problems[0].Message);

        // The other shop is untouched.
        JsonElement coffee = await app.QuoteAsync(
            "kiln-coffee",
            new { customer = "lin", lines = new[] { new { sku = "BEANS-HOUSE", quantity = 1 } } }
        );
        Assert.Equal(5m, coffee.Number("percent"));
    }

    [Fact]
    public async Task Approval_that_fails_holds_the_order()
    {
        using ShopApp app = new();
        app.Replace(
            "kiln-coffee",
            RulesStore.Approval,
            "fun approve(order) {\n    while (true) {}\n}\n"
        );

        JsonElement placed = await app.PlaceAsync(
            "kiln-coffee",
            new { customer = "lin", lines = new[] { new { sku = "KETTLE", quantity = 1 } } }
        );
        Assert.Equal("Hold", placed.GetProperty("order").Text("decision"));
        JsonElement problem = Assert.Single(placed.GetProperty("problems").EnumerateArray());
        Assert.Equal("approval.smolt", problem.Text("file"));
        // A limit's error says where the script was when it stopped: the loop.
        Assert.Equal(2, problem.GetProperty("line").GetInt32());
    }

    [Theory]
    [InlineData(
        "orders.on(\"orderPlaced\", e => {\n    throw \"the mail server is down\"\n})\n",
        "the mail server is down"
    )]
    [InlineData(
        "orders.on(\"orderPlaced\", e => {\n    while (true) {}\n})\n",
        "The script took more than 200,000 steps."
    )]
    public async Task A_handler_that_fails_doesnt_stop_the_order_being_placed(
        string events,
        string message
    )
    {
        using ShopApp app = new();
        Shop shop = app.Shop("harbour-books");
        app.Replace("harbour-books", RulesStore.Events, events);
        int notifications = shop.Notifications.Count;

        for (int i = 0; i < 2; i++)
        {
            JsonElement placed = await app.PlaceAsync(
                "harbour-books",
                new { customer = "ada", lines = new[] { new { sku = "BK-DUNE", quantity = 1 } } }
            );
            Assert.Equal("Approve", placed.GetProperty("order").Text("decision"));
            JsonElement problem = Assert.Single(placed.GetProperty("problems").EnumerateArray());
            Assert.Equal("events.smolt", problem.Text("file"));
            Assert.Contains(message, problem.Text("message"));
        }

        Assert.Equal(4, shop.Orders.Count);
        // The handlers of the events.smolt that was replaced are gone: nobody was thanked.
        Assert.Equal(notifications, shop.Notifications.Count);
    }

    [Fact]
    public async Task Replacing_the_events_script_swaps_its_handlers()
    {
        using ShopApp app = new();
        Shop shop = app.Shop("kiln-coffee");
        app.Replace(
            "kiln-coffee",
            RulesStore.Events,
            "orders.on(\"orderPlaced\", e => shop.tag(e.order, \"one\"))\n"
        );
        app.Replace(
            "kiln-coffee",
            RulesStore.Events,
            "orders.on(\"orderPlaced\", e => shop.tag(e.order, \"two\"))\n"
        );

        JsonElement placed = await app.PlaceAsync(
            "kiln-coffee",
            new { customer = "lin", lines = new[] { new { sku = "BEANS-HOUSE", quantity = 1 } } }
        );
        Assert.Equal(["two"], placed.GetProperty("order").Strings("tags"));
    }

    [Fact]
    public async Task A_failure_in_an_imported_file_names_that_file()
    {
        using ShopApp app = new();
        app.Replace(
            "harbour-books",
            "lib/loyalty.smolt",
            "fun tierPercent(tier) {\n    return nil + 1\n}\n\nfun yearsWithUs(customer) {\n    return 0\n}\n"
        );

        JsonElement quote = await app.QuoteAsync(
            "harbour-books",
            new { customer = "ada", lines = new[] { new { sku = "BK-DUNE", quantity = 1 } } }
        );
        JsonElement problem = Assert.Single(quote.GetProperty("problems").EnumerateArray());
        Assert.Equal("lib/loyalty.smolt", problem.Text("file"));
        Assert.Equal(2, problem.GetProperty("line").GetInt32());
    }

    [Theory]
    [InlineData(
        "import \"../kiln-coffee/pricing.smolt\" as other\n\nfun discount(order) {\n    return 50\n}\n"
    )]
    [InlineData(
        "import \"lib/../../kiln-coffee/pricing.smolt\" as other\n\nfun discount(order) {\n    return 50\n}\n"
    )]
    public async Task Rules_cant_import_another_shops_files(string rules)
    {
        using ShopApp app = new();
        app.Replace("harbour-books", RulesStore.Pricing, rules);

        JsonElement quote = await app.QuoteAsync(
            "harbour-books",
            new { customer = "ada", lines = new[] { new { sku = "BK-DUNE", quantity = 1 } } }
        );
        Assert.Equal(0m, quote.Number("percent"));
        JsonElement problem = Assert.Single(quote.GetProperty("problems").EnumerateArray());
        Assert.Contains("is outside the folder scripts may import from", problem.Text("message"));
    }

    [Fact]
    public async Task Rules_files_are_served_as_text()
    {
        using ShopApp app = new();
        HttpClient client = app.CreateClient();

        HttpResponseMessage pricing = await client.GetAsync(
            "/shops/harbour-books/rules/lib/loyalty.smolt"
        );
        Assert.Equal(HttpStatusCode.OK, pricing.StatusCode);
        Assert.Contains("fun tierPercent", await pricing.Content.ReadAsStringAsync());

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.GetAsync("/shops/harbour-books/rules/missing.smolt")).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.NotFound,
            (
                await client.GetAsync("/shops/harbour-books/rules/..%2Fkiln-coffee%2Fpricing.smolt")
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.GetAsync("/shops/harbour-books/rules/..%2F..%2Fseed.json")).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.GetAsync("/shops/nowhere/rules/pricing.smolt")).StatusCode
        );
    }

    [Fact]
    public async Task An_unknown_product_is_a_bad_request()
    {
        using ShopApp app = new();
        HttpResponseMessage response = await app.CreateClient()
            .PostAsync(
                "/shops/kiln-coffee/quote",
                new StringContent(
                    """{"customer":"lin","lines":[{"sku":"TEAPOT","quantity":1}]}""",
                    System.Text.Encoding.UTF8,
                    "application/json"
                )
            );
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("TEAPOT", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public void The_shops_rules_have_no_problems_in_the_editor()
    {
        using ShopApp app = new();
        _ = app.Services;
        foreach (string id in new[] { "harbour-books", "kiln-coffee" })
        {
            Shop shop = app.Shop(id);
            foreach (string file in app.Rules.Files(shop))
            {
                string path = app.Rules.PathOf(shop, file)!;
                string source = File.ReadAllText(path);

                // As the service sees them, and as VS Code does, from the shop's smolt-host.json.
                SmoltLang smolt = app.Scripts.Create(shop, file);
                LanguageService host = smolt.LanguageServiceFor(source, path);
                LanguageService described = LanguageService.Create(
                    source,
                    path,
                    new HostDescriptions().For(path).Files
                );
                foreach (LanguageService tooling in new[] { host, described })
                {
                    var problems = tooling
                        .Analysis.Diagnostics.Concat(tooling.GetNameDiagnostics())
                        .Concat(tooling.GetImportDiagnostics());
                    Assert.True(!problems.Any(), $"{id}/{file}: {string.Join("; ", problems)}");
                }
            }
        }
    }

    [Theory]
    [InlineData("harbour-books")]
    [InlineData("kiln-coffee")]
    public void Each_shops_folder_has_an_up_to_date_host_description(string id)
    {
        using ShopApp app = new();
        Shop shop = app.Shop(id);

        // Written at start-up, for a data folder anywhere.
        // Line endings aside: a checkout on Windows may give the kept copies CRLF.
        string written = File.ReadAllText(
                Path.Combine(app.Rules.FolderOf(shop), HostDescription.FileName)
            )
            .ReplaceLineEndings("\n");
        Assert.Equal(app.Scripts.Describe(shop).ReplaceLineEndings("\n"), written);

        // And the copy kept with the sample's rules, for editors opening the repository, is the same.
        string kept = Path.Combine(
            "samples",
            "shop",
            "data",
            "rules",
            id,
            HostDescription.FileName
        );
        Assert.True(
            written
                == File.ReadAllText(
                        Path.Combine(
                            AppContext.BaseDirectory,
                            "data",
                            "rules",
                            id,
                            HostDescription.FileName
                        )
                    )
                    .ReplaceLineEndings("\n"),
            $"{kept} is out of date: run the service once and copy its data/rules/{id}/{HostDescription.FileName} over it."
        );
    }
}
