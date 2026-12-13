using Smolt;
using Smolt.Modules;
using Smolt.Runtime;

namespace PricingHost;

/// <summary>An order the shop prices; the rules script reads it as order.total, order.customer and so on.</summary>
public sealed record Order(string Id, Customer Customer, IReadOnlyList<Line> Lines, string Code)
{
    public decimal Total => Lines.Sum(l => l.Price * l.Quantity);

    /// <summary>Why the order was given its discount: the rules add to this list itself.</summary>
    public List<string> Reasons { get; } = [];
}

public enum Tier
{
    Standard,
    Silver,
    Gold,
}

public sealed record Customer(string Name, int YearsWithUs, Tier Tier);

public sealed record Line(string Product, string Category, decimal Price, int Quantity);

/// <summary>What the rules may ask the shop, as the module Shop.</summary>
[SmoltModule("Shop")]
public sealed class ShopModule(IReadOnlySet<string> codes)
{
    [Doc("Whether a promotion code is live today.")]
    public bool CodeIsLive(string code) => codes.Contains(code.ToUpperInvariant());
}

public static class Program
{
    public static int Main(string[] args)
    {
        string path =
            args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "discounts.smolt");
        string rules = File.ReadAllText(path);

        Order[] orders =
        [
            new(
                "A-100",
                new("Ada", 6, Tier.Gold),
                [new("Kettle", "kitchen", 30m, 1), new("Mugs", "kitchen", 4m, 6)],
                ""
            ),
            new(
                "A-101",
                new("Grace", 0, Tier.Standard),
                [new("Desk", "office", 240m, 1)],
                "SPRING10"
            ),
            new(
                "A-102",
                new("Alan", 2, Tier.Standard),
                [new("Pens", "office", 1.5m, 40)],
                "EXPIRED"
            ),
            new(
                "A-103",
                new("Edsger", 11, Tier.Silver),
                [new("Chair", "office", 180m, 2), new("Lamp", "office", 35m, 1)],
                "SPRING10"
            ),
        ];

        SmoltLang smolt = new(Console.Out, Console.Error);

        // What the rules can use: the shop's module, the Order type (for the hint order: Order)
        // and the Tier enum (Tier.Gold), and nothing that reaches outside the script.
        smolt.AddModule(new ShopModule(new HashSet<string> { "SPRING10" }));
        smolt.AddType<Order>();
        smolt.AddType<Tier>();
        smolt.UseBuiltins(Builtins.Safe);
        smolt.Imports = ImportPolicy.None;
        smolt.Timeout = TimeSpan.FromSeconds(1);
        smolt.MaxSteps = 100_000;

        // The same checks an editor would show, made before anything runs.
        var tooling = smolt.LanguageServiceFor(rules, path);
        var problems = tooling.Analysis.Diagnostics.Concat(tooling.GetNameDiagnostics()).ToList();
        if (problems.Count > 0)
        {
            foreach (Diagnostic problem in problems)
                Console.Error.WriteLine(
                    $"{Path.GetFileName(path)}:{problem.Line}:{problem.Column}: {problem.Message}"
                );
            return 1;
        }

        smolt.Run(rules);
        if (smolt.HasError || smolt.HasRuntimeError)
            return 1;

        Console.WriteLine($"{"Order", -7}{"Customer", -9}{"Total", 9}{"Off", 9}{"Pays", 10}  Why");
        foreach (Order order in orders)
        {
            try
            {
                double percent = Math.Clamp(smolt.Call<double>("discount", order), 0, 50);
                decimal off = Math.Round(order.Total * (decimal)percent / 100, 2);
                Console.WriteLine(
                    $"{order.Id, -7}{order.Customer.Name, -9}{order.Total, 9:N2}{off, 9:N2}{order.Total - off, 10:N2}  {string.Join("; ", order.Reasons)}"
                );
            }
            catch (ScriptException e)
            {
                Console.WriteLine(
                    $"{order.Id, -7}{order.Customer.Name, -9}{order.Total, 9:N2}  the rules failed: {e.Message}"
                );
            }
        }

        return 0;
    }
}
