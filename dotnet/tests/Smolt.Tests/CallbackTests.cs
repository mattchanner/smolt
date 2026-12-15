namespace Smolt.Tests;

/// <summary>Smolt functions as .NET delegates, and .NET events handled with on and off.</summary>
public class CallbackTests
{
    public sealed class ShippedEventArgs(int id) : EventArgs
    {
        public int Id { get; } = id;
    }

    public delegate decimal PriceRule(decimal price, string code);

    public sealed class Shop
    {
        public List<decimal> Totals { get; } = [50m, 150m, 300m];

        public event EventHandler<ShippedEventArgs>? Shipped;

        public event Action<string>? Logged;

        public List<decimal> Where(Func<decimal, bool> keep) => Totals.Where(keep).ToList();

        public void Each(Action<decimal> action) => Totals.ForEach(action);

        public decimal Apply(PriceRule rule) => rule(100m, "VIP");

        public int Count(Func<decimal, bool> keep) => Totals.Count(keep);

        public void Ship(int id) => Shipped?.Invoke(this, new ShippedEventArgs(id));

        public void Log(string text) => Logged?.Invoke(text);

        public bool HasHandlers => Shipped != null;

        public bool HasLogHandlers => Logged != null;

        // The handlers as they are now, as an event source copies them before calling each.
        public EventHandler<ShippedEventArgs>? ShippedHandlers => Shipped;
    }

    private static (SmoltRunner Runner, Shop Shop) Host()
    {
        SmoltRunner runner = new();
        Shop shop = new();
        runner.Smolt.SetGlobal("shop", shop);
        return (runner, shop);
    }

    private static string[] Output(SmoltRunner runner, string source)
    {
        RunResult result = runner.Run(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    [Fact]
    public void A_function_is_passed_where_net_expects_a_delegate()
    {
        var (runner, _) = Host();

        Assert.Equal(
            ["[150, 300]", "50", "150", "300", "90", "2"],
            Output(
                runner,
                """
                print(shop.where((t) => t > 100))
                shop.each((t) => { print(t) })
                print(shop.apply((price, code) => code == "VIP" ? price * 0.9 : price))
                fun big(t) { return t >= 150 }
                print(shop.count(big))
                """
            )
        );
    }

    [Fact]
    public void A_function_taking_fewer_arguments_gets_the_first_ones()
    {
        var (runner, _) = Host();

        Assert.Equal(["7"], Output(runner, "print(shop.apply((price) => 7))"));
    }

    [Fact]
    public void A_wrong_result_or_an_error_in_the_function_is_the_scripts_error()
    {
        var (runner, _) = Host();

        RunResult wrong = runner.Run("shop.where((t) => \"yes\")");
        Assert.Contains("The function's result must be a boolean, not a string.", wrong.Errors);

        RunResult failing = runner.Run(
            """
            shop.where((t) => {
                throw "no"
            })
            """
        );
        Assert.Contains("no", failing.Errors);
        Assert.Contains("line 2", failing.Errors);
    }

    [Fact]
    public void On_handles_an_event_raised_while_the_script_runs()
    {
        var (runner, _) = Host();

        Assert.Equal(
            ["shipped 7", "shipped 8 by the shop", "log: hello"],
            Output(
                    runner,
                    """
                    shop.on("shipped", (e) => { print("shipped ${e.id}") })
                    shop.ship(7)
                    shop.off("shipped", nil)
                    """
                )
                .Concat(
                    Output(
                        Host().Runner,
                        """
                        shop.on("Shipped", (e, sender) => { print("shipped ${e.id} by ${sender == shop ? "the shop" : "?"}") })
                        shop.ship(8)
                        """
                    )
                )
                .Concat(
                    Output(
                        Host().Runner,
                        """
                        shop.on("logged", (text) => { print("log: ${text}") })
                        shop.log("hello")
                        """
                    )
                )
        );
    }

    [Fact]
    public void Off_removes_a_handler()
    {
        var (runner, shop) = Host();

        Assert.Equal(
            ["shipped 1", "true", "false"],
            Output(
                runner,
                """
                let handler = (e) => { print("shipped ${e.id}") }
                shop.on("shipped", handler)
                shop.ship(1)
                print(shop.off("shipped", handler))
                shop.ship(2)
                print(shop.off("shipped", handler))
                """
            )
        );
        Assert.False(shop.HasHandlers);
    }

    [Fact]
    public void An_unknown_event_is_an_error_naming_the_events()
    {
        var (runner, _) = Host();

        Assert.Contains(
            "Shop has no event 'sold'; it has shipped, logged.",
            runner.Run("shop.on(\"sold\", (e) => nil)").Errors
        );
    }

    [Fact]
    public async Task A_handler_raised_when_the_script_is_idle_runs_on_its_interpreter()
    {
        var (runner, shop) = Host();
        Output(
            runner,
            """
            let shipped = []
            shop.on("shipped", (e) => shipped.add(e.id))
            """
        );

        shop.Ship(3);
        await Task.Run(() => shop.Ship(4));

        Assert.Equal(["[3, 4]"], Output(runner, "print(shipped)"));
    }

    [Fact]
    public void A_handler_raised_on_another_thread_waits_for_the_script()
    {
        var (runner, shop) = Host();
        List<string> order = [];
        using ManualResetEventSlim handled = new();
        runner.Smolt.SetGlobal("note", (string text) =>
        {
            lock (order)
                order.Add(text);
        });
        runner.Smolt.SetGlobal("handled", () => handled.Set());
        runner.Smolt.SetGlobal("raiseLater", () =>
        {
            Task.Run(() => shop.Ship(9));
        });
        Output(runner, """shop.on("shipped", (e) => { note("handler"); handled() })""");

        // The run raises the event on another thread, then keeps going: the handler waits its turn.
        Output(
            runner,
            """
            raiseLater()
            let n = 0
            for (let i = 0; i < 200000; i++) n += 1
            note("script")
            """
        );

        Assert.True(handled.Wait(TimeSpan.FromSeconds(10)));
        Assert.Equal(["script", "handler"], order);
    }

    [Fact]
    public void A_handlers_error_raised_from_outside_reaches_the_raiser()
    {
        var (runner, shop) = Host();
        Output(runner, "shop.on(\"shipped\", (e) => { throw \"refused\" })");

        ScriptException error = Assert.Throws<ScriptException>(() => shop.Ship(1));
        Assert.Contains("refused", error.Message);
    }

    [Fact]
    public void A_handler_raised_from_outside_is_held_to_the_limits()
    {
        var (runner, shop) = Host();
        runner.Smolt.MaxSteps = 1000;
        Output(runner, "shop.on(\"shipped\", (e) => { while (true) {} })");

        Assert.Throws<ScriptException>(() => shop.Ship(1));
    }

    [Fact]
    public void The_host_gets_a_scripts_function_as_a_delegate()
    {
        var (runner, _) = Host();
        Output(runner, "fun discount(total) { return total > 100 ? 10 : 0 }");

        Func<decimal, decimal> discount = runner.Smolt.GetGlobal<Func<decimal, decimal>>(
            "discount"
        );

        Assert.Equal(10m, discount(150m));
        Assert.Equal(0m, discount(50m));
    }

    [Fact]
    public void On_and_off_are_offered_by_completion()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.SetGlobal("shop", new Shop());
        smolt.AddType<Shop>();
        Tooling.LanguageService service = smolt.LanguageServiceFor("let s = Shop()\ns.");

        string[] labels = service.GetCompletions(2, 3).Items.Select(i => i.Label).ToArray();
        Assert.Contains("on", labels);
        Assert.Contains("off", labels);
    }
}
