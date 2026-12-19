using System.Text;
using Acornima.Ast;
using BenchmarkDotNet.Attributes;
using Jint;

namespace Smolt.Benchmarks;

/// <summary>
/// Getting a script ready: parsing a larger script, and a fresh, limited engine per run, which is
/// how a host keeps one untrusted script from seeing what another left behind. Smolt can also
/// lease a set-up engine from a pool and put it back as it was (SmoltPool); Jint has no
/// equivalent, so that row is compared with Jint's fresh engine, the nearest thing it offers.
/// </summary>
[Config(typeof(BenchmarkConfig))]
public class StartupBenchmarks
{
    private const string SmoltRule = """
        fun discount(total, tier) {
            if (tier == "Gold") return total * 0.1
            if (total > 100) return total * 0.05
            return 0
        }
        let result = discount(150, "Silver")
        """;

    private const string JsRule = """
        function discount(total, tier) {
            if (tier == "Gold") return total * 0.1;
            if (total > 100) return total * 0.05;
            return 0;
        }
        var result = discount(150, "Silver");
        """;

    private string smoltLarge = "",
        jsLarge = "";
    private SmoltScript smoltScript = null!;
    private Prepared<Script> jsScript;
    private SmoltPool pool = null!;

    [GlobalSetup]
    public void Setup()
    {
        // 40 functions of 9 lines, about 360 lines, the same in each language.
        StringBuilder smolt = new(),
            js = new();
        for (int i = 1; i <= 40; i++)
        {
            smolt.Append(
                $$"""

                // Helper {{i}}.
                fun helper{{i}}(order, factor = {{i}}) {
                    let total = 0
                    for (let line in order.lines) {
                        total += line.price * factor
                    }
                    return total > 100 ? "large ${total}" : "small"
                }

                """
            );
            js.Append(
                $$"""

                // Helper {{i}}.
                function helper{{i}}(order, factor = {{i}}) {
                    let total = 0;
                    for (const line of order.lines) {
                        total += line.price * factor;
                    }
                    return total > 100 ? `large ${total}` : "small";
                }

                """
            );
        }

        smoltLarge = smolt.ToString();
        jsLarge = js.ToString();
        if (SmoltLang.Compile(smoltLarge).HasErrors)
            throw new InvalidOperationException("The large Smolt script doesn't compile.");

        smoltScript = SmoltLang.Compile(SmoltRule);
        jsScript = Engine.PrepareScript(JsRule);
        pool = new SmoltPool(
            _ => Task.FromResult(Engines.NewLimitedSmolt()),
            Environment.ProcessorCount
        );

        Engines.Same("fresh engine", Smolt_fresh_engine_run(), Jint_fresh_engine_run());
        Engines.Same("pooled engine", Smolt_pooled_engine_run(), Jint_fresh_engine_run());
    }

    [GlobalCleanup]
    public void Cleanup() => pool.Dispose();

    [Benchmark(Baseline = true), BenchmarkCategory("parse 360 lines")]
    public object Jint_parse() => Engine.PrepareScript(jsLarge);

    [Benchmark, BenchmarkCategory("parse 360 lines")]
    public object Smolt_parse() => SmoltLang.Compile(smoltLarge);

    [Benchmark(Baseline = true), BenchmarkCategory("fresh engine + run")]
    public double Jint_fresh_engine_run()
    {
        Engine jint = Engines.NewLimitedJint();
        jint.Execute(jsScript);
        return jint.GetValue("result").AsNumber();
    }

    [Benchmark, BenchmarkCategory("fresh engine + run")]
    public double Smolt_fresh_engine_run()
    {
        SmoltLang smolt = Engines.NewLimitedSmolt();
        smolt.Run(smoltScript);
        return smolt.GetGlobal<double>("result");
    }

    [Benchmark, BenchmarkCategory("fresh engine + run")]
    public double Smolt_pooled_engine_run()
    {
        using SmoltPool.Lease lease = pool.RentAsync().GetAwaiter().GetResult();
        lease.Smolt.Run(smoltScript);
        return lease.Smolt.GetGlobal<double>("result");
    }
}
