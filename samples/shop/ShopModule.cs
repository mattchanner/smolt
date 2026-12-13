using Smolt.Modules;

namespace ShopRules;

/// <summary>What a shop's rules may ask of the shop, given to every script as the module 'shop'.</summary>
[SmoltModule("shop")]
public sealed class ShopModule(Shop shop, ILogger logger)
{
    [Doc("The shop's name.")]
    public string Name => shop.Name;

    [Doc("The currency the shop's prices are in, such as GBP.")]
    public string Currency => shop.Currency;

    [Doc("The customer with this id, or nil.")]
    public Customer? Customer(string id) => shop.Customers.GetValueOrDefault(id);

    [Doc("The product with this SKU, or nil.")]
    public Product? Product(string sku) => shop.Products.GetValueOrDefault(sku);

    // A script can't make an Order with its constructor: a Smolt list doesn't convert to the
    // IReadOnlyList<Line> it takes. So the shop offers this, which rules' tests use.
    [Doc("A new order for a customer, from SKUs and quantities, as the service makes one for a quote: shop.order(\"ada\", { \"BK-DUNE\": 2 }, \"READMORE\").")]
    public Order Order(string customer, IReadOnlyDictionary<string, object?> lines, string code = "")
    {
        Customer who = shop.Customers.GetValueOrDefault(customer) ?? throw new ScriptError($"{shop.Name} has no customer '{customer}'.");
        List<Line> made = [];
        foreach ((string sku, object? quantity) in lines)
        {
            Product product = shop.Products.GetValueOrDefault(sku) ?? throw new ScriptError($"{shop.Name} has no product '{sku}'.");
            made.Add(new Line(product, quantity is decimal count && count == decimal.Truncate(count) && count > 0
                ? (int)count
                : throw new ScriptError($"The quantity of {sku} must be a whole number above 0.")));
        }

        return new Order("TEST", who, made, code);
    }

    [Doc("Whether a promotion code is live today.")]
    public bool CodeIsLive(string code) => shop.LiveCodes.Contains(code);

    [Doc("Sends a message to someone at the shop, such as \"orders\" or a customer's email address.")]
    public void Notify(string to, string message)
    {
        shop.Notify(to, message);
        logger.LogInformation("{Shop} notified {To}: {Message}", shop.Id, to, message);
    }

    [Doc("Labels an order for the shop's staff.")]
    public void Tag(Order order, string tag)
    {
        if (!order.Tags.Contains(tag))
            order.Tags.Add(tag);
    }

    [Doc("Writes a line to the service's log.")]
    public void Log(string message) => logger.LogInformation("{Shop}: {Message}", shop.Id, message);
}
