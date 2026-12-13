using System.Diagnostics;
using Smolt.Runtime;
using Xunit.Abstractions;

namespace Smolt.Tests;

/// <summary>SmoltLang.Compile: a script parsed once and run many times, by many SmoltLangs at once.</summary>
public sealed class CompiledScriptTests(ITestOutputHelper log) : IDisposable
{
    private readonly string folder = Path.Combine(
        AppContext.BaseDirectory,
        "compiled-tests",
        Guid.NewGuid().ToString("N")
    );

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    public sealed record Order(int Id, double Total);

    private static SmoltLang Create(StringWriter? output = null, StringWriter? errors = null) =>
        new(output ?? new StringWriter(), errors ?? new StringWriter())
        {
            Locator = new ModuleLocator(null, []),
        };

    private static void AssertNoErrors(SmoltLang smolt) =>
        Assert.False(smolt.HasError || smolt.HasRuntimeError, string.Join("\n", smolt.Diagnostics));

    private void Write(string name, string source)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, source.Replace("\r\n", "\n"));
    }

    private const string Rule = """
        fun square(x) { return x * x }
        let total = 0
        for (let i = 0; i < 100; i++) {
            total = total + square(n)
        }
        fun discount(order) {
            return order.total > limit ? order.total * rate : 0
        }
        """;

    [Fact]
    public void A_compiled_script_runs_in_two_SmoltLangs_with_their_own_globals()
    {
        SmoltScript script = SmoltLang.Compile(Rule + "\nlet limit = 100\nlet rate = 0.1");
        Assert.False(script.HasErrors);

        SmoltLang first = Create(),
            second = Create();
        first.SetGlobal("n", 2);
        second.SetGlobal("n", 3);
        first.Run(script);
        second.Run(script);
        AssertNoErrors(first);
        AssertNoErrors(second);

        Assert.Equal(400, first.GetGlobal<int>("total"));
        Assert.Equal(900, second.GetGlobal<int>("total"));
        Assert.Equal(15.0, first.Call<double>("discount", new Order(1, 150)));
        Assert.Equal(0, second.Call<int>("discount", new Order(2, 50)));
    }

    [Fact]
    public void A_compiled_script_runs_again_in_the_same_SmoltLang()
    {
        SmoltScript script = SmoltLang.Compile(
            """
            let runs = (runs ?? 0) + 1
            fun count() { return runs }
            """
        );
        SmoltLang smolt = Create();
        smolt.SetGlobal("runs", null);

        smolt.Run(script);
        smolt.Run(script);
        smolt.Run(script);

        AssertNoErrors(smolt);
        Assert.Equal(3, smolt.Call<int>("count"));
    }

    [Fact]
    public async Task One_script_runs_on_many_threads_at_once_without_their_globals_crossing()
    {
        SmoltScript script = SmoltLang.Compile(Rule + "\nlet limit = n * 10\nlet rate = n / 100");

        Task[] workers = Enumerable
            .Range(1, 8)
            .Select(n =>
                Task.Run(async () =>
                {
                    SmoltLang smolt = Create();
                    smolt.SetGlobal("n", n);
                    for (int run = 0; run < 25; run++)
                    {
                        if (run % 2 == 0)
                            smolt.Run(script);
                        else
                            await smolt.RunAsync(script);

                        AssertNoErrors(smolt);
                        Assert.Equal(100 * n * n, smolt.GetGlobal<int>("total"));
                        Assert.Equal(
                            (n * 10.0 + 10) * n / 100,
                            smolt.Call<double>("discount", new Order(run, n * 10.0 + 10)),
                            9
                        );
                    }
                })
            )
            .ToArray();

        await Task.WhenAll(workers);
    }

    [Fact]
    public void Compile_reports_mistakes_as_Check_does_and_running_reports_them_again()
    {
        const string source = "let x = 1\nlet y = x +\nreturn 2";
        SmoltScript script = SmoltLang.Compile(source);

        Assert.True(script.HasErrors);
        Assert.Equal(
            Create().Check(source).Select(d => d.ToString()),
            script.Diagnostics.Select(d => d.ToString())
        );

        StringWriter output = new(),
            errors = new();
        SmoltLang smolt = Create(output, errors);
        smolt.Run(script);

        Assert.True(smolt.HasError);
        Assert.Equal(script.Diagnostics, smolt.Diagnostics);
        Assert.Equal("", output.ToString());
        Assert.Contains(script.Diagnostics[0].Message, errors.ToString());
        Assert.False(smolt.HasGlobal("x"));
    }

    [Fact]
    public void A_runtime_error_in_a_compiled_script_is_reported_with_its_line()
    {
        SmoltLang smolt = Create();
        smolt.Run(SmoltLang.Compile("let a = 1\nprint(missing)"));

        Diagnostic error = Assert.Single(smolt.Diagnostics);
        Assert.Equal(DiagnosticKind.Runtime, error.Kind);
        Assert.Equal("Undefined variable 'missing'.", error.Message);
        Assert.Equal(2, error.Line);
    }

    [Fact]
    public void A_shared_script_respects_each_SmoltLangs_built_ins()
    {
        SmoltScript script = SmoltLang.Compile("let kind = type(File)");
        SmoltLang open = Create(),
            safe = Create();
        safe.UseBuiltins(Builtins.Safe);

        open.Run(script);
        safe.Run(script);

        AssertNoErrors(open);
        Assert.Equal(
            "'File' isn't available to this script.",
            Assert.Single(safe.Diagnostics).Message
        );
    }

    [Fact]
    public async Task A_compiled_script_imports_files_with_each_SmoltLang_keeping_its_own_copy()
    {
        Write(
            "counter.smolt",
            """
            let count = 0
            let step = 10
            fun bump(by = step) {
                count += by
                return count
            }
            """
        );
        SmoltScript script = SmoltLang.Compile(
            """
            import "counter.smolt" as counter
            let step = 1
            for (let i = 0; i < times; i++) counter.bump()
            let result = counter.count
            """
        );

        Task<int>[] runs = Enumerable
            .Range(1, 6)
            .Select(times =>
                Task.Run(() =>
                {
                    SmoltLang smolt = Create();
                    smolt.BaseDirectory = folder;
                    smolt.SetGlobal("times", times * 50);
                    smolt.Run(script);
                    AssertNoErrors(smolt);
                    return smolt.GetGlobal<int>("result");
                })
            )
            .ToArray();

        // A default value reads the globals of the file the function is in, not the caller's.
        Assert.Equal(Enumerable.Range(1, 6).Select(times => times * 500), await Task.WhenAll(runs));
    }

    [Fact]
    public void An_imported_file_is_read_again_on_each_run()
    {
        Write("value.smolt", "let value = 1");
        SmoltScript script = SmoltLang.Compile("import \"value.smolt\" as v\nlet result = v.value");
        SmoltLang smolt = Create();
        smolt.BaseDirectory = folder;

        smolt.Run(script);
        Assert.Equal(1, smolt.GetGlobal<int>("result"));

        Write("value.smolt", "let other = 0\nlet value = other + 2");
        smolt.Run(script);
        AssertNoErrors(smolt);
        Assert.Equal(2, smolt.GetGlobal<int>("result"));
    }

    [Fact]
    public void Evaluate_and_Run_with_source_share_the_globals_a_compiled_script_left()
    {
        SmoltLang smolt = Create();
        smolt.Run(SmoltLang.Compile("let x = 1\nfun f() { return x }"));
        smolt.Run("x = x + 1");
        smolt.Run("let x = x + 1");

        Assert.Equal(3, smolt.Evaluate<int>("f()"));
        Assert.Equal(3, smolt.Call<int>("f"));
    }

    private const string DiscountRule = """
        // Which discount an order gets.
        let limit = 100
        let rate = 0.1
        fun discount(order) {
            if (order["total"] > limit and order["lines"] > 2) return order["total"] * rate
            if (order["total"] > limit / 2) return 5
            return 0
        }
        let result = discount(order)
        """;

    /// <summary>
    /// The host benchmark: the same rule run 100,000 times, parsed each time against compiled once,
    /// as a 10-line rule and with 40 more functions it doesn't call (about 250 lines). Set
    /// SMOLT_BENCHMARK=1 and run it with -c Release --filter "FullyQualifiedName~Host_benchmark"
    /// --logger "console;verbosity=detailed" to see the times.
    /// </summary>
    [BenchmarkFact]
    public void Host_benchmark()
    {
        const int runs = 100_000;
        string helpers = string.Concat(
            Enumerable
                .Range(1, 40)
                .Select(i => $$"""

                    // Helper {{i}}.
                    fun helper{{i}}(order, factor = {{i}}) {
                        let total = 0
                        for (let line in order["items"] ?? []) {
                            total += line.price * factor
                        }
                        return total > limit ? "large ${total}" : "small"
                    }
                    """
                )
        );
        var order = new Dictionary<string, object?> { ["total"] = 150.0, ["lines"] = 3 };

        foreach (
            (string name, string source) in new[]
            {
                ("10 lines", DiscountRule),
                ("250 lines", DiscountRule + helpers),
            }
        )
        {
            SmoltLang parsed = Create();
            parsed.SetGlobal("order", order);
            parsed.Run(source); // warm up
            AssertNoErrors(parsed);
            Stopwatch watch = Stopwatch.StartNew();
            for (int i = 0; i < runs; i++)
                parsed.Run(source);
            TimeSpan parsing = watch.Elapsed;

            SmoltLang compiled = Create();
            compiled.SetGlobal("order", order);
            SmoltScript script = SmoltLang.Compile(source);
            compiled.Run(script);
            watch.Restart();
            for (int i = 0; i < runs; i++)
                compiled.Run(script);
            TimeSpan reusing = watch.Elapsed;

            Assert.Equal(15.0, compiled.GetGlobal<double>("result"));
            log.WriteLine(
                $"{name}, {runs:N0} runs: parsed each time {parsing.TotalMilliseconds:N0} ms ({parsing.TotalMicroseconds / runs:N1} us a run), "
                    + $"compiled once {reusing.TotalMilliseconds:N0} ms ({reusing.TotalMicroseconds / runs:N1} us a run)"
            );
        }
    }

    public enum Tier
    {
        Standard,
        Gold,
    }

    public sealed record Customer(string Name, Tier Tier);

    public sealed class HostOrder(Customer customer, decimal total)
    {
        public Customer Customer { get; } = customer;

        public decimal Total { get; } = total;

        public int Points { get; set; }

        public decimal Share(decimal part) => Total * part;
    }

    /// <summary>
    /// The host member benchmark: a loop reading a host object's members, setting one and calling
    /// one of its methods, against the same loop doing nothing with it. Run it as Host_benchmark.
    /// </summary>
    [BenchmarkFact]
    public void Host_member_benchmark()
    {
        const int rounds = 1_000_000;
        const string source = """
            fun empty(order, rounds) {
                let n = 0
                for (let i = 0; i < rounds; i++) { n = i }
                return n
            }
            fun reads(order, rounds) {
                let n = 0
                for (let i = 0; i < rounds; i++) { n = order.customer.tier }
                return n
            }
            fun calls(order, rounds) {
                let n = 0
                for (let i = 0; i < rounds; i++) { n = order.share(0.5) }
                return n
            }
            fun sets(order, rounds) {
                for (let i = 0; i < rounds; i++) { order.points = i }
                return order.points
            }
            """;
        SmoltLang smolt = Create();
        smolt.Run(source);
        AssertNoErrors(smolt);
        HostOrder order = new(new Customer("Ada", Tier.Gold), 10m);

        double Time(string function)
        {
            // The fastest of five, as other work on the machine only ever slows a round.
            smolt.Call(function, order, rounds / 10);
            double fastest = double.MaxValue;
            for (int i = 0; i < 5; i++)
            {
                Stopwatch watch = Stopwatch.StartNew();
                smolt.Call(function, order, rounds);
                fastest = Math.Min(fastest, watch.Elapsed.TotalNanoseconds / rounds);
            }

            return fastest;
        }

        double empty = Time("empty");
        log.WriteLine($"An empty pass: {empty:N0} ns");
        log.WriteLine($"order.customer.tier: {Time("reads") - empty:N0} ns more a pass");
        log.WriteLine($"order.share(0.5): {Time("calls") - empty:N0} ns more a pass");
        log.WriteLine($"order.points = i: {Time("sets") - empty:N0} ns more a pass");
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

    [Fact]
    public void A_script_compiled_with_its_path_names_it_in_its_errors()
    {
        string path = Path.Combine(folder, "pricing.smolt");

        SmoltScript broken = SmoltLang.Compile("let = 1", path);
        Assert.Equal(path, broken.Path);
        Assert.Equal(path, broken.Diagnostics.Single().File);

        SmoltScript failing = SmoltLang.Compile("fun price() {\n  return nil + 1\n}", path);
        SmoltLang smolt = Create();
        smolt.Run(failing);
        ScriptException error = Assert.Throws<ScriptException>(() => smolt.Call("price"));
        Assert.Equal(path, error.Diagnostics.Single().File);
        Assert.Equal(2, error.Diagnostics.Single().Line);
        Assert.Equal(path, error.ScriptStackTrace.Single().File);
        Assert.StartsWith("[pricing.smolt line 2]", error.Message.Split('\n')[1]);
    }

    [Fact]
    public void A_script_compiled_with_its_path_imports_from_its_own_folder()
    {
        Write("rules/lib/tax.smolt", "fun rate() { return 0.2 }");
        Write("rules/pricing.smolt", "import \"lib/tax.smolt\" as tax\nlet rate = tax.rate()");
        Write("rules/lib/loop.smolt", "import \"../cycle.smolt\" as back");
        Write("rules/cycle.smolt", "import \"lib/loop.smolt\" as loop");

        SmoltLang smolt = Create();
        smolt.BaseDirectory = Path.GetTempPath();
        string pricing = Path.Combine(folder, "rules", "pricing.smolt");
        smolt.Run(SmoltLang.Compile(File.ReadAllText(pricing), pricing));
        AssertNoErrors(smolt);
        Assert.Equal(0.2m, smolt.GetGlobal("rate"));

        string cycle = Path.Combine(folder, "rules", "cycle.smolt");
        smolt.Run(SmoltLang.Compile(File.ReadAllText(cycle), cycle));
        Assert.Equal(
            "These files import each other: cycle.smolt imports loop.smolt imports cycle.smolt.",
            smolt.Diagnostics.Single().Message
        );
    }

    [Fact]
    public void A_script_compiled_without_a_path_has_none()
    {
        SmoltScript script = SmoltLang.Compile("let = 1");

        Assert.Null(script.Path);
        Assert.Null(script.Diagnostics.Single().File);
    }
}
