using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShopRules;

/// <summary>One shop on the platform (a tenant), with its own customers, products, orders and rules.</summary>
public sealed class Shop(
    string id,
    string name,
    string currency,
    decimal maxDiscount,
    IEnumerable<string> liveCodes
)
{
    private readonly List<Notification> notifications = [];
    private readonly List<RuleProblem> problems = [];

    public string Id { get; } = id;

    public string Name { get; } = name;

    public string Currency { get; } = currency;

    /// <summary>The most the pricing rules may take off, as a percentage, whatever they return.</summary>
    public decimal MaxDiscount { get; } = maxDiscount;

    public IReadOnlySet<string> LiveCodes { get; } =
        liveCodes.ToHashSet(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, Customer> Customers { get; } = [];

    public Dictionary<string, Product> Products { get; } = [];

    public OrderBook Orders { get; } = new();

    public IReadOnlyList<Notification> Notifications
    {
        get
        {
            lock (notifications)
                return [.. notifications];
        }
    }

    /// <summary>The latest failures of the shop's rules, newest first.</summary>
    public IReadOnlyList<RuleProblem> Problems
    {
        get
        {
            lock (problems)
                return [.. problems];
        }
    }

    /// <summary>
    /// A copy of the shop with the same customers, products, codes and orders, and none of its
    /// notifications, problems or event handlers: what a rules file's tests run against, so a test
    /// can place orders and send messages without touching the real shop.
    /// </summary>
    public Shop Copy()
    {
        Shop copy = new(Id, Name, Currency, MaxDiscount, LiveCodes);
        foreach ((string id, Customer customer) in Customers)
            copy.Customers.Add(id, customer);
        foreach ((string sku, Product product) in Products)
            copy.Products.Add(sku, product);
        foreach (Order order in Orders.All)
            copy.Orders.Add(order);
        return copy;
    }

    public void Notify(string to, string message)
    {
        lock (notifications)
            notifications.Insert(0, new Notification(DateTimeOffset.UtcNow, to, message));
    }

    public void Report(RuleProblem problem)
    {
        lock (problems)
        {
            problems.Insert(0, problem);
            if (problems.Count > 20)
                problems.RemoveAt(problems.Count - 1);
        }
    }
}

public sealed record Notification(DateTimeOffset At, string To, string Message);

/// <summary>A rules script that failed or went past a limit; the host carried on without it.</summary>
public sealed record RuleProblem(
    string File,
    int Line,
    int Column,
    string Message,
    DateTimeOffset At
);

/// <summary>Every shop, loaded at start-up from data/seed.json.</summary>
public sealed class ShopDirectory
{
    private readonly Dictionary<string, Shop> shops = new(StringComparer.OrdinalIgnoreCase);

    public ShopDirectory(string seedFile)
    {
        JsonSerializerOptions options = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() },
        };
        Seed seed = JsonSerializer.Deserialize<Seed>(File.ReadAllText(seedFile), options)
            ?? throw new InvalidDataException($"{seedFile} is empty.");

        foreach (SeedShop s in seed.Shops)
        {
            Shop shop = new(s.Id, s.Name, s.Currency, s.MaxDiscount, s.LiveCodes);
            foreach (Customer customer in s.Customers)
                shop.Customers.Add(customer.Id, customer);
            foreach (Product product in s.Products)
                shop.Products.Add(product.Sku, product);

            foreach (SeedOrder o in s.Orders)
            {
                Order order = new(
                    o.Id,
                    shop.Customers[o.Customer],
                    [.. o.Lines.Select(l => new Line(shop.Products[l.Sku], l.Quantity))],
                    o.Code ?? ""
                )
                {
                    Percent = o.Percent,
                    Decision = o.Decision,
                    DecisionReason = "placed before the service started",
                    PlacedAt = o.PlacedAt,
                };
                order.Discount = Math.Round(order.Total * order.Percent / 100, 2);
                shop.Orders.Add(order);
            }

            shops.Add(shop.Id, shop);
        }
    }

    public IEnumerable<Shop> All => shops.Values;

    public Shop? Find(string id) => shops.GetValueOrDefault(id);

    private sealed record Seed(List<SeedShop> Shops);

    private sealed record SeedShop(
        string Id,
        string Name,
        string Currency,
        decimal MaxDiscount,
        List<string> LiveCodes,
        List<Customer> Customers,
        List<Product> Products,
        List<SeedOrder> Orders
    );

    private sealed record SeedOrder(
        string Id,
        string Customer,
        List<SeedLine> Lines,
        string? Code,
        decimal Percent,
        Decision Decision,
        DateTimeOffset PlacedAt
    );

    private sealed record SeedLine(string Sku, int Quantity);
}
