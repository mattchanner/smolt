using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Smolt;
using Smolt.Runtime;
using Smolt.Tooling;

namespace ShopRules.Scripting;

/// <summary>Limits and pool sizes for the shops' scripts, from the "Scripts" section of the configuration.</summary>
public sealed class ScriptOptions
{
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(1);

    public long MaxSteps { get; set; } = 200_000;

    public long MaxOutput { get; set; } = 20_000;

    /// <summary>How many set-up SmoltLangs to keep idle for each rules file of each shop.</summary>
    public int PoolSize { get; set; } = 8;
}

/// <summary>
/// Everything Smolt in the service: each shop's rules compiled once, a SmoltPool of set-up
/// SmoltLangs per shop and file, and the shop's event handlers. A rule that fails or goes past a
/// limit never fails a request: pricing falls back to no discount and approval to Hold, and the
/// problem is logged and kept on the shop for the page to show.
/// </summary>
public sealed class ShopScripts(
    RulesStore rules,
    IOptions<ScriptOptions> options,
    ILogger<ShopScripts> logger
) : IDisposable
{
    private readonly ConcurrentDictionary<string, Lazy<ShopRuleSet>> live = new(
        StringComparer.OrdinalIgnoreCase
    );
    private readonly ScriptOptions limits = options.Value;

    // The problems of the event handlers run by the order being placed on this flow, if any:
    // HandlerFailed is raised on the thread that placed the order, so PlaceAsync can collect them.
    private readonly AsyncLocal<List<RuleProblem>?> placing = new();

    /// <summary>
    /// A SmoltLang set up as every one of the shop's scripts is (see <see cref="Prepare"/>), writing
    /// what the script prints to the log. The pools use it, and so does the editor help.
    /// </summary>
    public SmoltLang Create(Shop shop, string file)
    {
        SmoltLang smolt = new(
            new LineWriter(line =>
                logger.LogInformation("{Shop}/{File}: {Text}", shop.Id, file, line)
            ),
            new LineWriter(line => logger.LogWarning("{Shop}/{File}: {Text}", shop.Id, file, line))
        );
        // Log.info("...", { ... }) in a rule goes to the service's log at its own level.
        smolt.Log = entry =>
            logger.Log(
                entry.Level switch
                {
                    ScriptLogLevel.Debug => LogLevel.Debug,
                    ScriptLogLevel.Info => LogLevel.Information,
                    ScriptLogLevel.Warning => LogLevel.Warning,
                    _ => LogLevel.Error,
                },
                "{Shop}/{File}: {Message} {@Fields}",
                shop.Id,
                file,
                entry.Message,
                entry.Fields
            );
        Prepare(smolt, shop, rules.FolderOf(shop), rules.FolderOf(shop));
        return smolt;
    }

    /// <summary>
    /// Sets a SmoltLang up as the shop's scripts run: the safe built-ins, imports of the shop's own
    /// files only, the limits, the host's types, the shop module and its orders. A check before a
    /// change goes live sets each test up with this too, given a copy of the shop.
    /// </summary>
    /// <param name="folder">The folder imports are found from: the rules file's own.</param>
    /// <param name="root">The shop's folder, which imports may not leave.</param>
    public void Prepare(SmoltLang smolt, Shop shop, string folder, string root)
    {
        smolt.UseBuiltins(Builtins.Safe);
        smolt.Imports = ImportPolicy.Scripts;
        // Imports stay in the shop's own folder: import "../other-shop/pricing.smolt" is an error.
        smolt.Locator = ModuleLocator.Within(root);
        smolt.BaseDirectory = folder;
        smolt.Timeout = limits.Timeout;
        smolt.MaxSteps = limits.MaxSteps;
        smolt.MaxOutput = limits.MaxOutput;

        smolt.AddType<Order>();
        smolt.AddType<Line>();
        smolt.AddType<Customer>();
        smolt.AddType<Product>();
        smolt.AddType<Approval>();
        smolt.AddType<Tier>();
        smolt.AddType<Decision>();
        smolt.AddModule(new ShopModule(shop, logger), "shop");
        smolt.SetGlobal(
            "orders",
            shop.Orders,
            "The shop's orders: all, forCustomer(id), and the event orderPlaced."
        );
    }

    /// <summary>
    /// Editor help for a rules file being edited in the page: completion, hover and signature help
    /// that know the host's types, the shop module and the orders, as the file will run. Imports
    /// are read as saved. Nothing runs, so the SmoltLang is only set up, never used.
    /// </summary>
    public LanguageService ToolingFor(Shop shop, string file, string source)
    {
        string path = rules.PathOf(shop, file)
            ?? throw new ArgumentException(
                $"'{file}' isn't a rules file of {shop.Id}.",
                nameof(file)
            );
        SmoltLang smolt = new(TextWriter.Null, TextWriter.Null);
        Prepare(smolt, shop, Path.GetDirectoryName(path)!, rules.FolderOf(shop));
        return smolt.LanguageServiceFor(source, path);
    }

    /// <summary>
    /// What the shop's scripts are given, as JSON for editors (<see cref="HostDescription"/>): saved
    /// as smolt-host.json in the shop's folder, it lets VS Code and the Smolt editor complete and
    /// check the rules files as this service runs them.
    /// </summary>
    public string Describe(Shop shop)
    {
        SmoltLang smolt = new(TextWriter.Null, TextWriter.Null);
        Prepare(smolt, shop, rules.FolderOf(shop), rules.FolderOf(shop));
        return smolt.DescribeHost();
    }

    /// <summary>
    /// Loads every shop's rules, so mistakes are logged at start-up and event handlers are in place,
    /// and brings each shop's smolt-host.json up to date with what this version of the service gives.
    /// </summary>
    public async Task LoadAsync(IEnumerable<Shop> shops)
    {
        foreach (Shop shop in shops)
        {
            rules.WriteHostDescription(shop, Describe(shop));
            ShopRuleSet set = RulesOf(shop);
            await Task.WhenAll(set.Pricing.WarmAsync(), set.Approval.WarmAsync());
        }
    }

    /// <summary>
    /// Saves a new version of a rules file and makes the shop's rules from it: compiled again, new
    /// pools, and the old event handlers swapped for the new. Nothing here checks the file first:
    /// <see cref="RulesCheck.AcceptAsync"/> calls this only for a version that passed its checks.
    /// </summary>
    public void Replace(Shop shop, string file, string source)
    {
        lock (shop)
        {
            rules.Write(shop, file, source);
            if (live.TryRemove(shop.Id, out Lazy<ShopRuleSet>? old) && old.IsValueCreated)
                old.Value.Dispose();
            _ = RulesOf(shop);
        }
    }

    /// <summary>Sets the order's discount from the shop's pricing.smolt, or none if the rules fail.</summary>
    public async Task<RuleProblem?> PriceAsync(
        Shop shop,
        Order order,
        CancellationToken cancellationToken
    )
    {
        decimal percent = 0;
        RuleProblem? problem = null;
        try
        {
            object? result = await RulesOf(shop)
                .Pricing.CallAsync("discount", cancellationToken, order);
            percent = result switch
            {
                null => 0,
                decimal exact => exact,
                double number when double.IsFinite(number) => (decimal)number,
                _ => throw Wrong($"discount(order) returned {Describe(result)}, not a percentage."),
            };
        }
        catch (ScriptException e)
        {
            problem = Report(shop, RulesStore.Pricing, e);
            order.Reasons.Clear();
            order.Reasons.Add("no discount: the pricing rules failed");
        }

        order.Percent = Math.Clamp(percent, 0, shop.MaxDiscount);
        order.Discount = Math.Round(order.Total * order.Percent / 100, 2);
        return problem;
    }

    /// <summary>Decides the order with the shop's approval.smolt, or holds it if the rules fail.</summary>
    public async Task<RuleProblem?> ApproveAsync(
        Shop shop,
        Order order,
        CancellationToken cancellationToken
    )
    {
        Approval approval;
        RuleProblem? problem = null;
        try
        {
            object? result = await RulesOf(shop)
                .Approval.CallAsync("approve", cancellationToken, order);
            approval = result switch
            {
                Approval given => given,
                Decision decision => new Approval(decision, ""),
                _ => throw Wrong($"approve(order) returned {Describe(result)}, not an Approval."),
            };
        }
        catch (ScriptException e)
        {
            problem = Report(shop, RulesStore.Approval, e);
            approval = new Approval(
                Decision.Hold,
                "held for a person to check: the approval rules failed"
            );
        }

        order.Decision = approval.Decision;
        order.DecisionReason = approval.Reason;
        return problem;
    }

    /// <summary>Prices, decides and places an order, which runs the shop's handlers of OrderPlaced.</summary>
    public async Task<IReadOnlyList<RuleProblem>> PlaceAsync(
        Shop shop,
        Order order,
        CancellationToken cancellationToken
    )
    {
        List<RuleProblem> problems = [];
        if (await PriceAsync(shop, order, cancellationToken) is { } pricing)
            problems.Add(pricing);
        if (await ApproveAsync(shop, order, cancellationToken) is { } approval)
            problems.Add(approval);

        // The handlers run as the event is raised, on this thread, each under the limits. One that
        // fails is reported through HandlerFailed (see Load), so the others still run.
        _ = RulesOf(shop);
        List<RuleProblem> handlers = [];
        placing.Value = handlers;
        try
        {
            shop.Orders.Place(order);
        }
        finally
        {
            placing.Value = null;
        }

        return [.. problems, .. handlers];
    }

    public void Dispose()
    {
        foreach (Lazy<ShopRuleSet> set in live.Values)
        {
            if (set.IsValueCreated)
                set.Value.Dispose();
        }
    }

    private ShopRuleSet RulesOf(Shop shop) =>
        live.GetOrAdd(shop.Id, _ => new Lazy<ShopRuleSet>(() => Load(shop))).Value;

    private ShopRuleSet Load(Shop shop)
    {
        SmoltPool PoolFor(string file) =>
            new(Compile(shop, file), () => Create(shop, file), limits.PoolSize);

        // events.smolt runs once, in a SmoltLang of its own that stays subscribed. Pooling it
        // would subscribe each SmoltLang in the pool, and every handler would run once per copy.
        SmoltLang events = Create(shop, RulesStore.Events);
        events.HandlerFailed += (_, e) =>
        {
            RuleProblem problem = Report(shop, RulesStore.Events, e.Error);
            placing.Value?.Add(problem);
        };
        events.Run(Compile(shop, RulesStore.Events));
        if (events.HasError || events.HasRuntimeError)
            Report(
                shop,
                RulesStore.Events,
                new ScriptException([.. events.Diagnostics.Where(d => !d.IsWarning)])
            );

        return new ShopRuleSet(PoolFor(RulesStore.Pricing), PoolFor(RulesStore.Approval), events);
    }

    // Compiled with its path, so its errors name the file, as those in files it imports do.
    private SmoltScript Compile(Shop shop, string file) =>
        SmoltLang.Compile(rules.Read(shop, file) ?? "", rules.PathOf(shop, file));

    /// <summary>Logs a rule's failure with where it happened and keeps it on the shop for the page.</summary>
    private RuleProblem Report(Shop shop, string file, ScriptException e)
    {
        Diagnostic? first = e.Diagnostics.FirstOrDefault(d => !d.IsWarning)
            ?? e.Diagnostics.FirstOrDefault();
        // Only the service's own complaints about a result (Wrong) have no file.
        string where = first?.File is { } path
            ? Path.GetRelativePath(rules.FolderOf(shop), path).Replace('\\', '/')
            : file;
        RuleProblem problem = new(
            where,
            first?.Line ?? 0,
            first?.Column ?? 0,
            first?.Message ?? e.Message,
            DateTimeOffset.UtcNow
        );
        shop.Report(problem);
        // The script's stack, innermost first: "tierPercent (loyalty.smolt line 2), discount (pricing.smolt line 14)".
        string trace = string.Join(", ", first?.StackTrace ?? []);
        logger.LogWarning(
            "{Shop}/{File}:{Line}:{Column}: {Message} The service carried on without the rule. {Trace}",
            shop.Id,
            problem.File,
            problem.Line,
            problem.Column,
            problem.Message,
            trace
        );
        return problem;
    }

    private static ScriptException Wrong(string message) =>
        new([new Diagnostic(DiagnosticKind.Runtime, 0, 0, 0, message)]);

    private static string Describe(object? value) =>
        value switch
        {
            null => "nil",
            string text => $"the string \"{text}\"",
            _ => value.GetType().Name,
        };

    /// <summary>One version of a shop's rules: the pools for pricing and approval, and the SmoltLang handling its events.</summary>
    private sealed record ShopRuleSet(SmoltPool Pricing, SmoltPool Approval, SmoltLang Events)
        : IDisposable
    {
        public void Dispose()
        {
            Pricing.Dispose();
            Approval.Dispose();
            // The old version's handlers go, so only the new version's run.
            Events.Unsubscribe();
        }
    }
}
