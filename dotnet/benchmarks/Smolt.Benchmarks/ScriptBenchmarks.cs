using BenchmarkDotNet.Attributes;
using Jint;
using Jint.Native;

namespace Smolt.Benchmarks;

/// <summary>
/// Work done entirely inside the script: each pair of files in Scripts/ defines run(), written the
/// way each language is normally written, and the host calls it once per operation, so the cost
/// of the call itself (well under a microsecond) is lost in the milliseconds of work.
/// </summary>
[Config(typeof(BenchmarkConfig))]
public class ScriptBenchmarks
{
    /// <summary>
    /// Every case in Scripts/, or those named in SMOLT_BENCHMARK_CASES (comma-separated), as
    /// BenchmarkDotNet can't pick parameters from its command line.
    /// </summary>
    public static IEnumerable<string> Cases =>
        Environment.GetEnvironmentVariable("SMOLT_BENCHMARK_CASES") is { Length: > 0 } chosen
            ? chosen.Split(
                ',',
                StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries
            )
            : AllCases;

    public static readonly string[] AllCases =
    [
        "fib",
        "loops",
        "objects",
        "strings",
        "words",
        "maps",
        "sort",
        "lambdas",
        "mandelbrot",
        "json",
    ];

    [ParamsSource(nameof(Cases))]
    public string Case { get; set; } = "";

    private SmoltLang smolt = null!;
    private Engine jint = null!;

    [GlobalSetup]
    public void Setup()
    {
        smolt = Engines.NewSmolt();
        jint = Engines.NewJint();
        if (Case == "json")
        {
            string input = Engines.OrdersJson();
            smolt.SetGlobal("input", input);
            jint.SetValue("input", input);
        }

        smolt.Run(Engines.Read(Case + ".smolt"));
        Engines.Check(smolt);
        jint.Execute(Engines.Read(Case + ".js"));
        Engines.Same(Case, Smolt(), Jint().ToObject());
    }

    [Benchmark(Baseline = true)]
    public JsValue Jint() => jint.Invoke("run");

    [Benchmark]
    public object? Smolt() => smolt.Call("run");
}
