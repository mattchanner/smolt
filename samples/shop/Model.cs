namespace ShopRules;

// The shop's own types, written as they would be without scripts in mind. Scripts read them in
// camelCase (order.customer.tier, line.product.price) and can make an Approval.

public enum Tier { Standard, Silver, Gold }

public enum Decision { Approve, Hold, Reject }

public sealed record Customer(string Id, string Name, string Email, Tier Tier, DateOnly Joined);

public sealed record Product(string Sku, string Name, string Category, decimal Price);

public sealed record Line(Product Product, int Quantity)
{
    public decimal Amount => Product.Price * Quantity;
}

/// <summary>What the approval rules decide about an order, and why.</summary>
public sealed record Approval(Decision Decision, string Reason);

public sealed class Order(string id, Customer customer, IReadOnlyList<Line> lines, string code)
{
    public string Id { get; } = id;

    public Customer Customer { get; } = customer;

    public IReadOnlyList<Line> Lines { get; } = lines;

    /// <summary>The promotion code the customer gave, or "".</summary>
    public string Code { get; } = code;

    public decimal Total => Lines.Sum(l => l.Amount);

    public int Items => Lines.Sum(l => l.Quantity);

    /// <summary>Why the order got its discount; the pricing rules add to it.</summary>
    public List<string> Reasons { get; } = [];

    /// <summary>Labels for the shop's staff, added when the order is placed.</summary>
    public List<string> Tags { get; } = [];

    /// <summary>The percentage taken off, once priced.</summary>
    public decimal Percent { get; set; }

    public decimal Discount { get; set; }

    public decimal Pays => Total - Discount;

    public Decision? Decision { get; set; }

    public string DecisionReason { get; set; } = "";

    public DateTimeOffset? PlacedAt { get; set; }
}

public sealed class OrderPlacedEventArgs(Order order) : EventArgs
{
    public Order Order { get; } = order;
}

/// <summary>A shop's orders. Placing one raises OrderPlaced.</summary>
public sealed class OrderBook
{
    private readonly List<Order> orders = [];
    private int numbered;

    public event EventHandler<OrderPlacedEventArgs>? OrderPlaced;

    public IReadOnlyList<Order> All
    {
        get
        {
            lock (orders)
                return [.. orders];
        }
    }

    public int Count
    {
        get
        {
            lock (orders)
                return orders.Count;
        }
    }

    public IReadOnlyList<Order> ForCustomer(string customerId)
    {
        lock (orders)
            return [.. orders.Where(o => o.Customer.Id == customerId)];
    }

    /// <summary>
    /// The number for a new order: 1001 for the first, and never the same twice, even for orders
    /// being placed at once. Internal, so scripts don't see it.
    /// </summary>
    internal int NextNumber()
    {
        lock (orders)
        {
            numbered = Math.Max(numbered, orders.Count) + 1;
            return 1000 + numbered;
        }
    }

    /// <summary>Records an order that was placed before the service started, without raising the event.</summary>
    public void Add(Order order)
    {
        lock (orders)
            orders.Add(order);
    }

    public void Place(Order order)
    {
        order.PlacedAt = DateTimeOffset.UtcNow;
        Add(order);
        OrderPlaced?.Invoke(this, new OrderPlacedEventArgs(order));
    }

    /// <summary>
    /// The handlers of OrderPlaced as they are now. ShopScripts compares this before and after
    /// running a shop's events.smolt, to find the handlers that script added and remove them when
    /// the rules are replaced (Smolt gives a host no way to drop a script's subscriptions).
    /// </summary>
    internal IReadOnlyList<EventHandler<OrderPlacedEventArgs>> OrderPlacedHandlers =>
        OrderPlaced?.GetInvocationList().Cast<EventHandler<OrderPlacedEventArgs>>().ToArray() ?? [];
}
