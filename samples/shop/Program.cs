using System.Text.Json.Serialization;
using ShopRules;
using ShopRules.Scripting;
using Smolt.Tooling;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// Data lives in memory, seeded from data/seed.json; each shop's rules are files in data/rules/<shop>.
string data = Path.GetFullPath(
    builder.Configuration["Data"] ?? Path.Combine(AppContext.BaseDirectory, "data")
);
builder.Services.AddSingleton(new ShopDirectory(Path.Combine(data, "seed.json")));
builder.Services.AddSingleton(new RulesStore(Path.Combine(data, "rules")));
builder.Services.Configure<ScriptOptions>(builder.Configuration.GetSection("Scripts"));
builder.Services.AddSingleton<ShopScripts>();
builder.Services.AddSingleton<RulesCheck>();
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter())
);

WebApplication app = builder.Build();
await app
    .Services.GetRequiredService<ShopScripts>()
    .LoadAsync(app.Services.GetRequiredService<ShopDirectory>().All);

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/shops", (ShopDirectory shops) =>
    shops.All.Select(s => new
    {
        s.Id,
        s.Name,
        s.Currency,
    })
);

app.MapGet("/shops/{shop}", (string shop, ShopDirectory shops, RulesStore rules) =>
    shops.Find(shop) is { } s
        ? Results.Ok(
            new
            {
                s.Id,
                s.Name,
                s.Currency,
                s.MaxDiscount,
                Customers = s.Customers.Values,
                Products = s.Products.Values,
                Orders = s.Orders.All.Reverse().Select(OrderView.Of),
                s.Notifications,
                s.Problems,
                Rules = rules.Files(s),
            }
        )
        : Results.NotFound()
);

app.MapPost(
    "/shops/{shop}/quote",
    async (
        string shop,
        OrderRequest request,
        ShopDirectory shops,
        ShopScripts scripts,
        HttpContext http
    ) =>
    {
        if (shops.Find(shop) is not { } s)
            return Results.NotFound();
        if (request.ToOrder(s, "quote") is not { } order)
            return Results.ValidationProblem(request.Problems(s));

        RuleProblem? problem = await scripts.PriceAsync(s, order, http.RequestAborted);
        return Results.Ok(
            new
            {
                order.Total,
                order.Percent,
                order.Discount,
                order.Pays,
                order.Reasons,
                Problems = problem == null ? [] : new[] { problem },
            }
        );
    }
);

app.MapPost(
    "/shops/{shop}/orders",
    async (
        string shop,
        OrderRequest request,
        ShopDirectory shops,
        ShopScripts scripts,
        HttpContext http
    ) =>
    {
        if (shops.Find(shop) is not { } s)
            return Results.NotFound();
        if (
            request.ToOrder(s, $"{s.Id[..2].ToUpperInvariant()}-{s.Orders.NextNumber()}")
            is not { } order
        )
            return Results.ValidationProblem(request.Problems(s));

        IReadOnlyList<RuleProblem> problems = await scripts.PlaceAsync(
            s,
            order,
            http.RequestAborted
        );
        return Results.Created(
            $"/shops/{s.Id}/orders/{order.Id}",
            new { Order = OrderView.Of(order), Problems = problems }
        );
    }
);

app.MapGet(
    "/shops/{shop}/rules/{**file}",
    (string shop, string file, ShopDirectory shops, RulesStore rules) =>
        shops.Find(shop) is { } s && rules.Read(s, file) is { } source
            ? Results.Text(source, "text/plain; charset=utf-8")
            : Results.NotFound()
);

// A new version of a rules file, as the body's text: checked, and made live only if it passes.
// Otherwise 422 with the problems, and the old version keeps running.
app.MapPut(
    "/shops/{shop}/rules/{**file}",
    async (
        string shop,
        string file,
        HttpRequest request,
        ShopDirectory shops,
        RulesStore rules,
        RulesCheck check
    ) =>
    {
        if (shops.Find(shop) is not { } s || rules.PathOf(s, file) == null)
            return Results.NotFound();

        using StreamReader reader = new(request.Body);
        string source = await reader.ReadToEndAsync(request.HttpContext.RequestAborted);
        CheckResult result = await check.AcceptAsync(
            s,
            file,
            source,
            request.HttpContext.RequestAborted
        );
        return result.Accepted ? Results.Ok(result) : Results.UnprocessableEntity(result);
    }
);

// The same checks without saving, for the editor's problems as you type.
app.MapPost(
    "/shops/{shop}/rules/check",
    async (
        string shop,
        CheckRequest request,
        ShopDirectory shops,
        RulesStore rules,
        RulesCheck check,
        HttpContext http
    ) =>
        shops.Find(shop) is { } s && rules.PathOf(s, request.File) != null
            ? Results.Ok(
                await check.CheckAsync(s, request.File, request.Source, http.RequestAborted)
            )
            : Results.NotFound()
);

// Editor help for the page's editor, from the library's own tooling. Lines and columns count from 1,
// columns in UTF-16 units, as in JavaScript strings.
app.MapPost(
    "/shops/{shop}/rules/complete",
    (
        string shop,
        EditorRequest request,
        ShopDirectory shops,
        RulesStore rules,
        ShopScripts scripts
    ) => Help(shop, request, shops, rules, scripts, tooling =>
        {
            CompletionResult found = tooling.GetCompletions(request.Line, request.Column);
            return new { From = found.ReplaceStartColumn, found.Items };
        })
);

app.MapPost(
    "/shops/{shop}/rules/hover",
    (
        string shop,
        EditorRequest request,
        ShopDirectory shops,
        RulesStore rules,
        ShopScripts scripts
    ) =>
        Help(shop, request, shops, rules, scripts, tooling =>
            tooling.GetHover(request.Line, request.Column)
        )
);

app.MapPost(
    "/shops/{shop}/rules/signature",
    (
        string shop,
        EditorRequest request,
        ShopDirectory shops,
        RulesStore rules,
        ShopScripts scripts
    ) =>
        Help(shop, request, shops, rules, scripts, tooling =>
            tooling.GetSignatureHelp(request.Line, request.Column)
        )
);

app.Run();

static IResult Help<T>(
    string shop,
    EditorRequest request,
    ShopDirectory shops,
    RulesStore rules,
    ShopScripts scripts,
    Func<LanguageService, T> answer
) =>
    shops.Find(shop) is { } s && rules.PathOf(s, request.File) != null
        ? answer(scripts.ToolingFor(s, request.File, request.Source)) is { } found
            ? Results.Json(found)
            : Results.Content("null", "application/json")
        : Results.NotFound();

/// <summary>A rules file's text as it is being edited, to check.</summary>
public sealed record CheckRequest(string File, string Source);

/// <summary>A rules file's text as it is being edited, and the caret's 1-based line and column.</summary>
public sealed record EditorRequest(string File, string Source, int Line, int Column);

/// <summary>An order as the page and the API's callers send it: a customer, products and quantities, and a code.</summary>
public sealed record OrderRequest(string Customer, IReadOnlyList<LineRequest> Lines, string? Code)
{
    public Order? ToOrder(Shop shop, string id) =>
        Problems(shop).Count > 0
            ? null
            : new Order(
                id,
                shop.Customers[Customer],
                [.. Lines.Select(l => new Line(shop.Products[l.Sku], l.Quantity))],
                Code?.Trim() ?? ""
            );

    public Dictionary<string, string[]> Problems(Shop shop)
    {
        Dictionary<string, string[]> problems = [];
        if (Customer == null || !shop.Customers.ContainsKey(Customer))
            problems["customer"] = [$"{shop.Name} has no customer '{Customer}'."];
        if (Lines == null || Lines.Count == 0)
            problems["lines"] = ["An order needs at least one line."];
        else if (Lines.FirstOrDefault(l => !shop.Products.ContainsKey(l.Sku)) is { } unknown)
            problems["lines"] = [$"{shop.Name} has no product '{unknown.Sku}'."];
        else if (Lines.Any(l => l.Quantity <= 0))
            problems["lines"] = ["Each quantity must be at least 1."];
        return problems;
    }
}

public sealed record LineRequest(string Sku, int Quantity);

/// <summary>What the API shows of an order.</summary>
public sealed record OrderView(
    string Id,
    string Customer,
    IReadOnlyList<LineView> Lines,
    string Code,
    decimal Total,
    decimal Percent,
    decimal Discount,
    decimal Pays,
    IReadOnlyList<string> Reasons,
    Decision? Decision,
    string DecisionReason,
    IReadOnlyList<string> Tags,
    DateTimeOffset? PlacedAt
)
{
    public static OrderView Of(Order o) =>
        new(
            o.Id,
            o.Customer.Name,
            [
                .. o.Lines.Select(l => new LineView(
                    l.Product.Sku,
                    l.Product.Name,
                    l.Quantity,
                    l.Amount
                )),
            ],
            o.Code,
            o.Total,
            o.Percent,
            o.Discount,
            o.Pays,
            [.. o.Reasons],
            o.Decision,
            o.DecisionReason,
            [.. o.Tags],
            o.PlacedAt
        );
}

public sealed record LineView(string Sku, string Name, int Quantity, decimal Amount);

/// <summary>Visible to the tests, which start the service with WebApplicationFactory.</summary>
public partial class Program;
