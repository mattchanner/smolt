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

    [Doc("Whether a promotion code is live today.")]
    public bool CodeIsLive(string code) => shop.LiveCodes.Contains(code);

    [Doc(
        "Sends a message to someone at the shop, such as \"orders\" or a customer's email address."
    )]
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
