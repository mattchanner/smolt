using Smolt.Runtime;
using static Smolt.Tests.CallbackTests;

namespace Smolt.Tests;

/// <summary>SmoltLang.Snapshot and Restore: putting a script's state back as it was after set-up.</summary>
public sealed class SnapshotTests : IDisposable
{
    private readonly string folder = Path.Combine(
        AppContext.BaseDirectory,
        "snapshot-tests",
        Guid.NewGuid().ToString("N")
    );

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    private static SmoltLang Loaded(string source)
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter())
        {
            Locator = new ModuleLocator(null, []),
        };
        smolt.Run(source);
        Assert.False(smolt.HasError || smolt.HasRuntimeError, string.Join("\n", smolt.Diagnostics));
        return smolt;
    }

    [Fact]
    public void Restore_puts_back_the_values_of_globals()
    {
        SmoltLang smolt = Loaded(
            """
            let count = 0
            let name = "start"
            fun bump() {
                count += 1
                name = "bumped"
                return count
            }
            """
        );
        SmoltSnapshot snapshot = smolt.Snapshot();

        Assert.Equal(1m, smolt.Call("bump"));
        Assert.Equal(2m, smolt.Call("bump"));
        Assert.True(smolt.Restore(snapshot));

        Assert.Equal(0m, smolt.GetGlobal("count"));
        Assert.Equal("start", smolt.GetGlobal("name"));
        Assert.Equal(1m, smolt.Call("bump"));
        Assert.True(smolt.Restore(snapshot));
        Assert.Equal(1m, smolt.Call("bump"));
    }

    [Fact]
    public void Restore_undoes_changes_inside_lists_maps_sets_and_instances()
    {
        SmoltLang smolt = Loaded(
            """
            class Counter {
                init() { self.hits = 0 }
                hit() { self.hits++ }
            }
            let seen = [1, 2]
            let same = seen
            let totals = { a: 1 }
            let tags = Set(["x"])
            let counter = Counter()
            let nested = { list: [[1]] }
            fun change() {
                seen.add(3)
                totals.b = 2
                totals.a = 10
                tags.add("y")
                counter.hit()
                counter.extra = true
                nested.list[0].add(2)
            }
            """
        );
        SmoltSnapshot snapshot = smolt.Snapshot();

        smolt.Call("change");
        Assert.Equal(3, smolt.Evaluate<int>("same.count()"));
        Assert.True(smolt.Restore(snapshot));

        Assert.Equal("[1, 2]", smolt.Evaluate<string>("str(seen)"));
        Assert.True(smolt.Evaluate<bool>("seen == same"));
        smolt.Evaluate("seen.add(9)");
        Assert.Equal("[1, 2, 9]", smolt.Evaluate<string>("str(same)"));
        Assert.True(smolt.Restore(snapshot));
        Assert.Equal("Map {\"a\": 1}", smolt.Evaluate<string>("str(totals)"));
        Assert.Equal("Set {\"x\"}", smolt.Evaluate<string>("str(tags)"));
        Assert.Equal(0, smolt.Evaluate<int>("counter.hits"));
        Assert.Equal("[]", smolt.Evaluate<string>("str(dir(counter).filter(n => n == \"extra\"))"));
        Assert.Equal("[[1]]", smolt.Evaluate<string>("str(nested.list)"));
    }

    [Fact]
    public void Restore_puts_back_the_variables_closures_hold()
    {
        SmoltLang smolt = Loaded(
            """
            fun counter() {
                let n = 0
                return () => {
                    n += 1
                    return n
                }
            }
            let next = counter()
            """
        );
        SmoltSnapshot snapshot = smolt.Snapshot();

        smolt.Call("next");
        smolt.Call("next");
        Assert.True(smolt.Restore(snapshot));

        Assert.Equal(1m, smolt.Call("next"));
    }

    [Fact]
    public void Restore_removes_globals_defined_since_even_where_a_function_found_one()
    {
        SmoltLang smolt = Loaded("fun later() { return extra }");
        SmoltSnapshot snapshot = smolt.Snapshot();

        smolt.Evaluate("let extra = 5");
        Assert.Equal(5m, smolt.Call("later"));
        Assert.True(smolt.Restore(snapshot));

        Assert.False(smolt.HasGlobal("extra"));
        ScriptException error = Assert.Throws<ScriptException>(() => smolt.Call("later"));
        Assert.Equal("Undefined variable 'extra'.", error.Diagnostics.Single().Message);
    }

    [Fact]
    public void Restore_puts_back_the_state_of_imported_files()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(
            Path.Combine(folder, "tally.smolt"),
            """
            let _count = 0
            let seen = []
            fun add(x) {
                _count += 1
                seen.add(x)
                return _count
            }
            """
        );
        string main = Path.Combine(folder, "main.smolt");
        SmoltLang smolt = new(new StringWriter(), new StringWriter())
        {
            Locator = new ModuleLocator(null, []),
        };
        smolt.Run(
            SmoltLang.Compile(
                "import \"tally.smolt\" as tally\nfun add(x) { return tally.add(x) }",
                main
            )
        );
        Assert.False(smolt.HasError || smolt.HasRuntimeError, string.Join("\n", smolt.Diagnostics));
        SmoltSnapshot snapshot = smolt.Snapshot();

        smolt.Call("add", "a");
        smolt.Call("add", "b");
        Assert.True(smolt.Restore(snapshot));

        Assert.Equal(1m, smolt.Call("add", "c"));
        Assert.Equal("[\"c\"]", smolt.Evaluate<string>("str(tally.seen)"));
    }

    [Fact]
    public void Restore_after_a_call_stopped_by_a_limit_leaves_nothing_half_done()
    {
        SmoltLang smolt = Loaded(
            """
            let items = []
            fun fill() {
                while (true) { items.add(1) }
            }
            """
        );
        smolt.MaxSteps = 100;
        SmoltSnapshot snapshot = smolt.Snapshot();

        Assert.Throws<ScriptException>(() => smolt.Call("fill"));
        Assert.True(smolt.Evaluate<int>("items.count()") > 0);
        Assert.True(smolt.Restore(snapshot));

        Assert.Equal(0, smolt.Evaluate<int>("items.count()"));
    }

    [Fact]
    public void Restore_after_running_the_script_again_brings_back_the_first_run()
    {
        SmoltLang smolt = Loaded("let version = 1\nfun which() { return version }");
        SmoltSnapshot snapshot = smolt.Snapshot();

        smolt.Run("let version = 2\nlet added = true\nfun which() { return version * 10 }");
        Assert.Equal(20m, smolt.Call("which"));
        Assert.True(smolt.Restore(snapshot));

        Assert.Equal(1m, smolt.Call("which"));
        Assert.False(smolt.HasGlobal("added"));

        smolt.Reset();
        Assert.True(smolt.Restore(snapshot));
        Assert.Equal(1m, smolt.Call("which"));
    }

    [Fact]
    public void Restore_leaves_what_the_host_owns_alone()
    {
        Shop shop = new();
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.SetGlobal("shop", shop);
        smolt.Run("fun add(x) { shop.totals.add(x) }");
        SmoltSnapshot snapshot = smolt.Snapshot();

        smolt.Call("add", 7);
        Assert.True(smolt.Restore(snapshot));

        Assert.Equal([50m, 150m, 300m, 7m], shop.Totals);
    }

    [Fact]
    public void Restore_removes_event_handlers_added_since_and_keeps_those_from_before()
    {
        Shop shop = new();
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.SetGlobal("shop", shop);
        smolt.Run(
            """
            let shipped = []
            shop.on("shipped", (e) => shipped.add(e.id))
            fun listen() { shop.on("logged", (text) => shipped.add(text)) }
            """
        );
        SmoltSnapshot snapshot = smolt.Snapshot();

        smolt.Call("listen");
        Assert.True(shop.HasLogHandlers);
        Assert.True(smolt.Restore(snapshot));

        Assert.False(shop.HasLogHandlers);
        Assert.True(shop.HasHandlers);
        shop.Ship(4);
        Assert.Equal("[4]", smolt.Evaluate<string>("str(shipped)"));
        Assert.Equal(1, smolt.Unsubscribe());
    }

    [Fact]
    public void Restore_is_refused_once_a_handler_from_before_is_gone()
    {
        Shop shop = new();
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.SetGlobal("shop", shop);
        smolt.Run("let count = 0\nshop.on(\"shipped\", (e) => count++)");
        SmoltSnapshot snapshot = smolt.Snapshot();

        smolt.Evaluate("count = 5");
        smolt.Unsubscribe();

        Assert.False(smolt.Restore(snapshot));
        Assert.Equal(5m, smolt.GetGlobal("count"));
    }

    [Fact]
    public void A_snapshot_belongs_to_its_SmoltLang()
    {
        SmoltLang first = Loaded("let x = 1"),
            second = Loaded("let x = 1");

        Assert.Throws<ArgumentException>(() => second.Restore(first.Snapshot()));
    }

    [Fact]
    public async Task Snapshot_and_restore_wait_for_no_one_while_a_call_runs()
    {
        using ManualResetEventSlim entered = new(),
            release = new();
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.SetGlobal("wait", () =>
        {
            entered.Set();
            release.Wait();
        });
        smolt.Run("fun slow() { wait() }");
        SmoltSnapshot snapshot = smolt.Snapshot();

        Task call = smolt.CallAsync("slow");
        entered.Wait();
        Assert.Throws<InvalidOperationException>(() => smolt.Restore(snapshot));
        Assert.Throws<InvalidOperationException>(() => smolt.Snapshot());
        release.Set();
        await call;

        Assert.True(smolt.Restore(snapshot));
    }

    [Fact]
    public void A_snapshot_counts_what_it_holds()
    {
        SmoltLang smolt = Loaded("let a = [1, [2]]\nlet b = { c: Set([1]) }\nlet n = 1");

        SmoltSnapshot snapshot = smolt.Snapshot();

        Assert.Equal(4, snapshot.Values);
        Assert.True(snapshot.Globals >= 3);
    }
}
