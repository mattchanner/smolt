using System.Collections.Concurrent;
using System.Diagnostics;
using Smolt.Runtime;
using Xunit.Abstractions;
using static Smolt.Tests.CallbackTests;

namespace Smolt.Tests;

/// <summary>SmoltPool: set-up SmoltLangs for one script, rented by many callers at once.</summary>
public sealed class SmoltPoolTests(ITestOutputHelper log) : IDisposable
{
    private readonly string folder = Path.Combine(
        AppContext.BaseDirectory,
        "pool-tests",
        Guid.NewGuid().ToString("N")
    );

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    private const string Counter = """
        let calls = 0
        let seen = []
        fun call(x) {
            calls += 1
            seen.add(x)
            return calls
        }
        fun spin() { while (true) { seen.add(1) } }
        """;

    private int made;

    private SmoltLang SetUp()
    {
        Interlocked.Increment(ref made);
        return new SmoltLang(new StringWriter(), new StringWriter())
        {
            Locator = new ModuleLocator(null, []),
            MaxSteps = 1000,
        };
    }

    private SmoltPool Pool(string source = Counter, int size = 2) =>
        new(SmoltLang.Compile(source), SetUp, size);

    [Fact]
    public async Task A_rented_SmoltLang_comes_back_as_it_was_after_set_up()
    {
        using SmoltPool pool = Pool();

        using (SmoltPool.Lease lease = await pool.RentAsync())
        {
            Assert.Equal(1m, lease.Smolt.Call("call", "a"));
            Assert.Equal(2m, lease.Smolt.Call("call", "b"));
        }

        using (SmoltPool.Lease lease = await pool.RentAsync())
        {
            Assert.Equal(1m, lease.Smolt.Call("call", "c"));
            Assert.Equal("[\"c\"]", lease.Smolt.Evaluate<string>("str(seen)"));
        }

        Assert.Equal(1, made);
        Assert.Equal(1, pool.Idle);
    }

    [Fact]
    public async Task One_stopped_by_a_limit_is_put_back_and_kept()
    {
        using SmoltPool pool = Pool();
        SmoltLang first;
        using (SmoltPool.Lease lease = await pool.RentAsync())
        {
            first = lease.Smolt;
            await Assert.ThrowsAsync<ScriptException>(() => lease.Smolt.CallAsync("spin"));
        }

        using (SmoltPool.Lease lease = await pool.RentAsync())
        {
            Assert.Same(first, lease.Smolt);
            Assert.Equal(0, lease.Smolt.Evaluate<int>("seen.count()"));
        }
    }

    [Fact]
    public async Task Disposing_a_lease_twice_gives_it_back_once()
    {
        using SmoltPool pool = Pool(size: 4);
        SmoltPool.Lease lease = await pool.RentAsync();

        lease.Dispose();
        pool.Return(lease);

        Assert.Equal(1, pool.Idle);
        SmoltPool.Lease again = await pool.RentAsync();
        SmoltPool.Lease another = await pool.RentAsync();
        Assert.NotSame(again.Smolt, another.Smolt);
    }

    [Fact]
    public async Task No_more_than_its_size_are_kept_idle()
    {
        using SmoltPool pool = Pool(size: 2);
        SmoltPool.Lease[] leases = await Task.WhenAll(
            Enumerable.Range(0, 5).Select(_ => pool.RentAsync())
        );

        foreach (SmoltPool.Lease lease in leases)
            lease.Dispose();

        Assert.Equal(5, made);
        Assert.Equal(2, pool.Idle);
    }

    [Fact]
    public async Task A_script_that_fails_to_load_is_remembered()
    {
        using SmoltPool pool = Pool("let x = nil + 1");

        await pool.WarmAsync();
        ScriptException first = await Assert.ThrowsAsync<ScriptException>(() => pool.RentAsync());
        ScriptException second = await Assert.ThrowsAsync<ScriptException>(() => pool.RentAsync());

        Assert.Same(first, second);
        Assert.Same(first, pool.Failure);
        Assert.Equal(1, made);
        Assert.Contains("operator '+'", first.Diagnostics.Single().Message);
    }

    [Fact]
    public async Task A_script_with_a_mistake_fails_to_load_too()
    {
        using SmoltPool pool = Pool("let = 1");

        ScriptException error = await Assert.ThrowsAsync<ScriptException>(() => pool.RentAsync());

        Assert.Equal(DiagnosticKind.Syntax, error.Diagnostics.Single().Kind);
    }

    [Fact]
    public async Task A_create_callback_may_throw_to_say_the_script_failed()
    {
        int calls = 0;
        using SmoltPool pool = new(
            _ =>
            {
                calls++;
                throw new ScriptException([
                    new Diagnostic(DiagnosticKind.Runtime, 0, 0, 0, "No rules file."),
                ]);
            },
            2
        );

        await pool.WarmAsync();
        await Assert.ThrowsAsync<ScriptException>(() => pool.RentAsync());

        Assert.Equal(1, calls);
        Assert.Equal("No rules file.", pool.Failure!.Diagnostics.Single().Message);
    }

    [Fact]
    public async Task One_whose_state_cant_be_put_back_is_dropped()
    {
        Shop shop = new();
        using SmoltPool pool = new(
            SmoltLang.Compile(
                """
                let handler = (e) => nil
                shop.on("shipped", handler)
                fun stop() { shop.off("shipped", handler) }
                """
            ),
            () =>
            {
                SmoltLang smolt = SetUp();
                smolt.SetGlobal("shop", shop);
                return smolt;
            },
            2
        );

        SmoltLang first;
        using (SmoltPool.Lease lease = await pool.RentAsync())
        {
            first = lease.Smolt;
            lease.Smolt.Call("stop");
        }

        Assert.Equal(0, pool.Idle);
        using SmoltPool.Lease next = await pool.RentAsync();
        Assert.NotSame(first, next.Smolt);
        Assert.True(shop.HasHandlers);
    }

    [Fact]
    public async Task Disposing_the_pool_removes_the_handlers_of_those_it_kept()
    {
        Shop shop = new();
        SmoltPool pool = new(
            SmoltLang.Compile("shop.on(\"shipped\", (e) => nil)\nfun f() { return 1 }"),
            () =>
            {
                SmoltLang smolt = SetUp();
                smolt.SetGlobal("shop", shop);
                return smolt;
            },
            2
        );
        SmoltPool.Lease held = await pool.RentAsync();
        await pool.WarmAsync();

        pool.Dispose();
        Assert.True(shop.HasHandlers);
        held.Dispose();

        Assert.False(shop.HasHandlers);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => pool.RentAsync());
    }

    [Fact]
    public async Task Many_callers_rent_at_once_and_each_sees_a_fresh_script()
    {
        using SmoltPool pool = Pool(size: 4);
        ConcurrentBag<SmoltLang> used = [];

        object?[] results = await Task.WhenAll(
            Enumerable
                .Range(0, 200)
                .Select(i =>
                    Task.Run(async () =>
                    {
                        using SmoltPool.Lease lease = await pool.RentAsync();
                        used.Add(lease.Smolt);
                        object? first = await lease.Smolt.CallAsync(
                            "call",
                            CancellationToken.None,
                            i
                        );
                        object? second = await lease.Smolt.CallAsync(
                            "call",
                            CancellationToken.None,
                            i
                        );
                        Assert.Equal(1m, first);
                        Assert.Equal($"[{i}, {i}]", lease.Smolt.Evaluate<string>("str(seen)"));
                        return second;
                    })
                )
        );

        Assert.All(results, result => Assert.Equal(2m, result));
        Assert.Equal(made, used.Distinct().Count());
        Assert.True(pool.Idle <= 4);
    }

    [Fact]
    public async Task The_pool_calls_a_function_for_the_caller()
    {
        using SmoltPool pool = Pool();

        Assert.Equal(1, await pool.CallAsync<int>("call", CancellationToken.None, "a"));
        Assert.Equal(1m, await pool.CallAsync("call", CancellationToken.None, "b"));
        Assert.Equal(1, pool.Idle);
    }

    /// <summary>
    /// What snapshots and pools cost. Set SMOLT_BENCHMARK=1 and run it with -c Release --filter
    /// "FullyQualifiedName~Pool_benchmark" --logger "console;verbosity=detailed" to see the times.
    /// </summary>
    [BenchmarkFact]
    public async Task Pool_benchmark()
    {
        const int runs = 20_000;
        string globals =
            string.Concat(Enumerable.Range(1, 12).Select(i => $"let value{i} = {i}\n"))
            + "let rates = { gold: 10, silver: 5 }\nlet codes = [\"A\", \"B\", \"C\"]\n"
            + "class Rule { init(n) { self.n = n } }\nlet rule = Rule(3)\n"
            + string.Concat(
                Enumerable.Range(1, 4).Select(i => $"fun helper{i}(x) {{ return x + {i} }}\n")
            )
            + "fun price(total) { return total * (rates[\"gold\"] ?? 0) / 100 }\n";
        Directory.CreateDirectory(folder);
        File.WriteAllText(
            Path.Combine(folder, "lib.smolt"),
            globals.Replace("fun price", "fun libPrice")
        );
        string main = Path.Combine(folder, "main.smolt");

        foreach (
            (string name, SmoltScript script) in new[]
            {
                ("about 20 globals", SmoltLang.Compile(globals)),
                (
                    "with an import",
                    SmoltLang.Compile("import \"lib.smolt\" as lib\n" + globals, main)
                ),
            }
        )
        {
            SmoltLang smolt = SetUp();
            smolt.MaxSteps = null;
            smolt.Run(script);
            Assert.False(
                smolt.HasError || smolt.HasRuntimeError,
                string.Join("\n", smolt.Diagnostics)
            );

            SmoltSnapshot snapshot = smolt.Snapshot();
            Stopwatch watch = Stopwatch.StartNew();
            for (int i = 0; i < runs; i++)
                snapshot = smolt.Snapshot();
            TimeSpan snapshots = watch.Elapsed;

            watch.Restart();
            for (int i = 0; i < runs; i++)
                smolt.Restore(snapshot);
            TimeSpan restores = watch.Elapsed;

            watch.Restart();
            for (int i = 0; i < runs; i++)
                smolt.Call("price", 100);
            TimeSpan calls = watch.Elapsed;

            using SmoltPool pool = new(
                script,
                () =>
                {
                    SmoltLang pooled = SetUp();
                    pooled.MaxSteps = null;
                    return pooled;
                },
                4
            );
            await pool.WarmAsync();
            watch.Restart();
            for (int i = 0; i < runs; i++)
            {
                using SmoltPool.Lease lease = await pool.RentAsync();
                lease.Smolt.Call("price", 100);
            }

            TimeSpan rounds = watch.Elapsed;

            log.WriteLine(
                $"{name} ({snapshot.Globals} globals, {snapshot.Values} values): snapshot {snapshots.TotalMicroseconds / runs:N2} us, "
                    + $"restore {restores.TotalMicroseconds / runs:N2} us, Call {calls.TotalMicroseconds / runs:N2} us, "
                    + $"rent + Call + return {rounds.TotalMicroseconds / runs:N2} us"
            );
        }
    }

    /// <summary>A test that only runs when SMOLT_BENCHMARK is set, as it takes a while.</summary>
    private sealed class BenchmarkFactAttribute : FactAttribute
    {
        public BenchmarkFactAttribute()
        {
            if (System.Environment.GetEnvironmentVariable("SMOLT_BENCHMARK") is null or "")
                Skip = "A benchmark: set SMOLT_BENCHMARK=1 to run it.";
        }
    }
}
