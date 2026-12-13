using System.Text.Json.Serialization;
using ShopRules;
using ShopRules.Scripting;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// Data lives in memory, seeded from data/seed.json; each shop's rules are files in data/rules/<shop>.
string data = Path.GetFullPath(builder.Configuration["Data"] ?? Path.Combine(AppContext.BaseDirectory, "data"));
builder.Services.AddSingleton(new ShopDirectory(Path.Combine(data, "seed.json")));
builder.Services.AddSingleton(new RulesStore(Path.Combine(data, "rules")));
builder.Services.Configure<ScriptOptions>(builder.Configuration.GetSection("Scripts"));
builder.Services.AddSingleton<ShopScripts>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

WebApplication app = builder.Build();
await app.Services.GetRequiredService<ShopScripts>().LoadAsync(app.Services.GetRequiredService<ShopDirectory>().All);

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/shops", (ShopDirectory shops) =>
    shops.All.Select(s => new { s.Id, s.Name, s.Currency }));

app.MapGet("/shops/{shop}", (string shop, ShopDirectory shops, RulesStore rules) =>
    shops.Find(shop) is { } s
        ? Results.Ok(new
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
        })
        : Results.NotFound());

app.MapPost("/shops/{shop}/quote", async (string shop, OrderRequest request, ShopDirectory shops, ShopScripts scripts, HttpContext http) =>
{
    if (shops.Find(shop) is not { } s)
        return Results.NotFound();
    if (request.ToOrder(s, "quote") is not { } order)
        return Results.ValidationProblem(request.Problems(s));

    RuleProblem? problem = await scripts.PriceAsync(s, order, http.RequestAborted);
    return Results.Ok(new
    {
        order.Total,
        order.Percent,
        order.Discount,
        order.Pays,
        order.Reasons,
        Problems = problem == null ? [] : new[] { problem },
    });
});

app.MapPost("/shops/{shop}/orders", async (string shop, OrderRequest request, ShopDirectory shops, ShopScripts scripts, HttpContext http) =>
{
    if (shops.Find(shop) is not { } s)
        return Results.NotFound();
    if (request.ToOrder(s, $"{s.Id[..2].ToUpperInvariant()}-{1001 + s.Orders.Count}") is not { } order)
        return Results.ValidationProblem(request.Problems(s));

    IReadOnlyList<RuleProblem> problems = await scripts.PlaceAsync(s, order, http.RequestAborted);
    return Results.Created($"/shops/{s.Id}/orders/{order.Id}", new { Order = OrderView.Of(order), Problems = problems });
});

app.MapGet("/shops/{shop}/rules/{**file}", (string shop, string file, ShopDirectory shops, RulesStore rules) =>
    shops.Find(shop) is { } s && rules.Read(s, file) is { } source
        ? Results.Text(source, "text/plain; charset=utf-8")
        : Results.NotFound());

app.Run();

/// <summary>An order as the page and the API's callers send it: a customer, products and quantities, and a code.</summary>
public sealed record OrderRequest(string Customer, IReadOnlyList<LineRequest> Lines, string? Code)
{
    public Order? ToOrder(Shop shop, string id) =>
        Problems(shop).Count > 0
            ? null
            : new Order(id, shop.Customers[Customer], [.. Lines.Select(l => new Line(shop.Products[l.Sku], l.Quantity))], Code?.Trim() ?? "");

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
    string Id, string Customer, IReadOnlyList<LineView> Lines, string Code, decimal Total, decimal Percent, decimal Discount,
    decimal Pays, IReadOnlyList<string> Reasons, Decision? Decision, string DecisionReason, IReadOnlyList<string> Tags, DateTimeOffset? PlacedAt)
{
    public static OrderView Of(Order o) => new(
        o.Id, o.Customer.Name, [.. o.Lines.Select(l => new LineView(l.Product.Sku, l.Product.Name, l.Quantity, l.Amount))], o.Code,
        o.Total, o.Percent, o.Discount, o.Pays, [.. o.Reasons], o.Decision, o.DecisionReason, [.. o.Tags], o.PlacedAt);
}

public sealed record LineView(string Sku, string Name, int Quantity, decimal Amount);

/// <summary>Visible to the tests, which start the service with WebApplicationFactory.</summary>
public partial class Program;
