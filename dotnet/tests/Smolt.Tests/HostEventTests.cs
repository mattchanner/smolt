using static Smolt.Tests.CallbackTests;

namespace Smolt.Tests;

/// <summary>A host removing the handlers its scripts added with on, and taking their failures.</summary>
public class HostEventTests
{
    private static (SmoltRunner Runner, Shop Shop) Host(Shop? shop = null)
    {
        SmoltRunner runner = new();
        shop ??= new Shop();
        runner.Smolt.SetGlobal("shop", shop);
        return (runner, shop);
    }

    private static void Run(SmoltRunner runner, string source)
    {
        RunResult result = runner.Run(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
    }

    [Fact]
    public void Unsubscribe_removes_every_handler_the_script_added()
    {
        var (runner, shop) = Host();
        Run(
            runner,
            """
            let shipped = []
            let handler = (e) => shipped.add(e.id)
            shop.on("shipped", handler)
            shop.on("shipped", (e) => shipped.add(-e.id))
            shop.on("logged", (text) => nil)
            shop.on("logged", (text) => nil)
            shop.off("logged", nil)
            """
        );

        Assert.Equal(4, runner.Smolt.Unsubscribe());

        Assert.False(shop.HasHandlers);
        Assert.False(shop.HasLogHandlers);
        shop.Ship(1);
        Assert.Equal(
            ["[]", "false"],
            runner.Run("print(shipped)\nprint(shop.off(\"shipped\", handler))").Output
        );
        Assert.Equal(0, runner.Smolt.Unsubscribe());
    }

    [Fact]
    public void Off_after_on_leaves_nothing_to_unsubscribe()
    {
        var (runner, _) = Host();
        Run(
            runner,
            """
            let handler = (e) => nil
            shop.on("shipped", handler)
            shop.off("shipped", handler)
            """
        );

        Assert.Equal(0, runner.Smolt.Unsubscribe());
    }

    [Fact]
    public void Reset_removes_the_handlers()
    {
        var (runner, shop) = Host();
        Run(runner, "shop.on(\"shipped\", (e) => nil)");

        runner.Smolt.Reset();

        Assert.False(shop.HasHandlers);
    }

    [Fact]
    public void Unsubscribe_leaves_other_scripts_handlers()
    {
        var (first, shop) = Host();
        var (second, _) = Host(shop);
        Run(first, "shop.on(\"shipped\", (e) => nil)");
        Run(second, "let shipped = []\nshop.on(\"shipped\", (e) => shipped.add(e.id))");

        first.Smolt.Unsubscribe();
        shop.Ship(5);

        Assert.Equal(["[5]"], second.Run("print(shipped)").Output);
    }

    [Fact]
    public void A_handler_already_being_raised_doesnt_run_once_removed()
    {
        var (runner, shop) = Host();
        Run(runner, "let shipped = []\nshop.on(\"shipped\", (e) => shipped.add(e.id))");
        EventHandler<ShippedEventArgs> copied = shop.ShippedHandlers!;

        runner.Smolt.Unsubscribe();
        copied(shop, new ShippedEventArgs(6));

        Assert.Equal(["[]"], runner.Run("print(shipped)").Output);
    }

    [Fact]
    public void HandlerFailed_takes_a_failure_so_the_raiser_and_other_handlers_carry_on()
    {
        var (runner, shop) = Host();
        List<HandlerFailedEventArgs> failures = [];
        object? afterwards = null;
        runner.Smolt.HandlerFailed += (sender, e) =>
        {
            failures.Add(e);
            // Free again by now, so the host may call into the script.
            afterwards = ((SmoltLang)sender!).Evaluate("1 + 1");
        };
        Run(runner, "shop.on(\"shipped\", (e) => { throw \"refused ${e.id}\" })");
        bool othersRan = false;
        shop.Shipped += (_, _) => othersRan = true;

        shop.Ship(7);

        HandlerFailedEventArgs failure = Assert.Single(failures);
        Assert.Equal("Shipped", failure.EventName);
        Assert.Contains("refused 7", failure.Error.Message);
        Assert.Equal(1, failure.Error.Diagnostics[0].Line);
        Assert.True(othersRan);
        Assert.Equal(2m, afterwards);
    }

    [Fact]
    public void HandlerFailed_takes_a_handler_stopped_by_a_limit()
    {
        var (runner, shop) = Host();
        runner.Smolt.MaxSteps = 1000;
        List<HandlerFailedEventArgs> failures = [];
        runner.Smolt.HandlerFailed += (_, e) => failures.Add(e);
        Run(runner, "shop.on(\"shipped\", (e) => { while (true) {} })");

        shop.Ship(1);

        Assert.Contains("steps", Assert.Single(failures).Error.Message);
    }

    [Fact]
    public async Task HandlerFailed_takes_failures_raised_on_several_threads_at_once()
    {
        var (runner, shop) = Host();
        int failures = 0;
        runner.Smolt.HandlerFailed += (_, _) => Interlocked.Increment(ref failures);
        Run(runner, "shop.on(\"shipped\", (e) => { throw \"refused\" })");

        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() => shop.Ship(i))));

        Assert.Equal(8, failures);
    }

    [Fact]
    public void HandlerFailed_takes_any_delegate_returning_nothing_that_the_script_gave_the_host()
    {
        var (runner, _) = Host();
        Action<int>? stored = null;
        runner.Smolt.SetGlobal("whenReady", (Action<int> action) =>
        {
            stored = action;
        });
        List<HandlerFailedEventArgs> failures = [];
        runner.Smolt.HandlerFailed += (_, e) => failures.Add(e);
        Run(runner, "whenReady((n) => { throw \"not ready\" })");

        stored!(1);

        HandlerFailedEventArgs failure = Assert.Single(failures);
        Assert.Null(failure.EventName);
        Assert.Contains("not ready", failure.Error.Message);
    }

    [Fact]
    public void A_function_with_a_result_still_throws_to_its_caller()
    {
        var (runner, _) = Host();
        runner.Smolt.HandlerFailed += (_, _) => Assert.Fail("A result can't be made up.");
        Run(runner, "fun discount(total) { throw \"no discount\" }");

        Func<decimal, decimal> discount = runner.Smolt.GetGlobal<Func<decimal, decimal>>(
            "discount"
        );

        Assert.Contains("no discount", Assert.Throws<ScriptException>(() => discount(1m)).Message);
    }

    [Fact]
    public void A_handler_failing_while_the_script_runs_is_the_scripts_error()
    {
        var (runner, _) = Host();
        runner.Smolt.HandlerFailed += (_, _) =>
            Assert.Fail("The script raised the event, so the error is its own.");

        RunResult result = runner.Run(
            """
            shop.on("shipped", (e) => { throw "refused" })
            shop.ship(1)
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("refused", result.Errors);
    }

    [Fact]
    public void Without_HandlerFailed_a_failure_still_reaches_the_raiser()
    {
        var (runner, shop) = Host();
        Run(runner, "shop.on(\"shipped\", (e) => { throw \"refused\" })");

        Assert.Throws<ScriptException>(() => shop.Ship(1));
    }
}
