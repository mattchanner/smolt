using BenchmarkDotNet.Attributes;
using Jint;

namespace Smolt.Benchmarks;

/// <summary>
/// Where the host and the script meet, which is most of what an embedded script's time goes on:
/// the host calling script functions, and scripts reading .NET objects and calling .NET code.
/// Each engine is used through its ordinary hosting API with its default options, so Jint sees
/// .NET members by their .NET names (order.Total) and Smolt by camelCase ones (order.total).
/// </summary>
[Config(typeof(BenchmarkConfig))]
public class HostBenchmarks
{
    private const string SmoltSource = """
        fun identity(x) {
            return x
        }

        // A pricing rule of the kind a host calls once per order.
        fun discount(order) {
            let rate = 0
            if (order.customer.tier == "Gold") {
                rate = 0.1
            } else if (order.total > 100) {
                rate = 0.05
            }
            if (order.itemCount >= 200) {
                rate += 0.02
            }
            return order.total * rate
        }

        fun readTotal(order, times) {
            let sum = 0
            for (let i = 0; i < times; i++) {
                sum += order.total
            }
            return sum
        }

        fun callHost(times) {
            let sum = 0
            for (let i = 0; i < times; i++) {
                sum += tax(i)
            }
            return sum
        }

        fun lineTotal(lines) {
            let sum = 0
            for (let line in lines) {
                sum += line.price * line.qty
            }
            return sum
        }
        """;

    private const string JsSource = """
        function identity(x) {
            return x;
        }

        // A pricing rule of the kind a host calls once per order.
        function discount(order) {
            let rate = 0;
            if (order.Customer.Tier == "Gold") {
                rate = 0.1;
            } else if (order.Total > 100) {
                rate = 0.05;
            }
            if (order.ItemCount >= 200) {
                rate += 0.02;
            }
            return order.Total * rate;
        }

        function readTotal(order, times) {
            let sum = 0;
            for (let i = 0; i < times; i++) {
                sum += order.Total;
            }
            return sum;
        }

        function callHost(times) {
            let sum = 0;
            for (let i = 0; i < times; i++) {
                sum += tax(i);
            }
            return sum;
        }

        function lineTotal(lines) {
            let sum = 0;
            for (const line of lines) {
                sum += line.Price * line.Qty;
            }
            return sum;
        }
        """;

    /// <summary>How many reads or calls the loops inside the script make.</summary>
    public const int Times = 10_000;

    private readonly Order order = Order.Sample();
    private SmoltLang smolt = null!;
    private SmoltLang inPlace = null!;
    private Engine jint = null!;

    [GlobalSetup]
    public void Setup()
    {
        static double Tax(double amount) => amount * 1.2;
        smolt = Engines.NewSmolt();
        smolt.SetGlobal("tax", (Func<double, double>)Tax);
        smolt.Run(SmoltSource);
        Engines.Check(smolt);

        // The same, run on the caller's thread: see docs/performance.md for what that gives up.
        inPlace = Engines.NewSmolt();
        inPlace.RunInPlace = true;
        inPlace.Run(SmoltSource);
        Engines.Check(inPlace);

        jint = Engines.NewJint();
        jint.SetValue("tax", (Func<double, double>)Tax);
        jint.Execute(JsSource);

        Engines.Same("identity", Smolt_call_empty(), Jint_call_empty());
        Engines.Same("discount", Smolt_call_rule(), Jint_call_rule());
        Engines.Same("discount in place", Smolt_in_place_call_rule(), Jint_call_rule());
        Engines.Same("readTotal", Smolt_read_property_10k(), Jint_read_property_10k());
        Engines.Same("callHost", Smolt_call_host_10k(), Jint_call_host_10k());
        Engines.Same("lineTotal", Smolt_iterate_host_list(), Jint_iterate_host_list());
    }

    // The host calls a function that returns its argument: the call's own cost.

    [Benchmark(Baseline = true), BenchmarkCategory("call empty")]
    public double Jint_call_empty() => jint.Invoke("identity", 1).AsNumber();

    [Benchmark, BenchmarkCategory("call empty")]
    public double Smolt_call_empty() => smolt.Call<double>("identity", 1);

    [Benchmark, BenchmarkCategory("call empty")]
    public double Smolt_in_place_call_empty() => inPlace.Call<double>("identity", 1);

    // The host calls a pricing rule with a .NET object: the rules-engine case.

    [Benchmark(Baseline = true), BenchmarkCategory("call rule")]
    public double Jint_call_rule() => jint.Invoke("discount", order).AsNumber();

    [Benchmark, BenchmarkCategory("call rule")]
    public double Smolt_call_rule() => smolt.Call<double>("discount", order);

    [Benchmark, BenchmarkCategory("call rule")]
    public double Smolt_in_place_call_rule() => inPlace.Call<double>("discount", order);

    // The script reads a .NET property 10,000 times.

    [Benchmark(Baseline = true), BenchmarkCategory("read property x10k")]
    public double Jint_read_property_10k() => jint.Invoke("readTotal", order, Times).AsNumber();

    [Benchmark, BenchmarkCategory("read property x10k")]
    public double Smolt_read_property_10k() => smolt.Call<double>("readTotal", order, Times);

    // The script calls a .NET delegate 10,000 times.

    [Benchmark(Baseline = true), BenchmarkCategory("call host x10k")]
    public double Jint_call_host_10k() => jint.Invoke("callHost", Times).AsNumber();

    [Benchmark, BenchmarkCategory("call host x10k")]
    public double Smolt_call_host_10k() => smolt.Call<double>("callHost", Times);

    // The script loops over a .NET list of 100 records.

    [Benchmark(Baseline = true), BenchmarkCategory("iterate host list")]
    public double Jint_iterate_host_list() => jint.Invoke("lineTotal", order.Lines).AsNumber();

    [Benchmark, BenchmarkCategory("iterate host list")]
    public double Smolt_iterate_host_list() => smolt.Call<double>("lineTotal", order.Lines);
}
