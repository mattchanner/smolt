using BenchmarkDotNet.Attributes;
using Jint;

namespace Smolt.Benchmarks;

/// <summary>
/// What each engine's limits cost: a time limit, a step (statement) limit and a memory limit,
/// as a host running untrusted scripts sets them, against the same engine with none.
/// </summary>
[Config(typeof(BenchmarkConfig))]
public class LimitsBenchmarks
{
    [Params("fib", "loops", "objects")]
    public string Case { get; set; } = "";

    private SmoltLang smolt = null!,
        smoltLimited = null!;
    private Engine jint = null!,
        jintLimited = null!;

    [GlobalSetup]
    public void Setup()
    {
        smolt = Engines.NewSmolt();
        smoltLimited = Engines.NewLimitedSmolt();
        jint = Engines.NewJint();
        jintLimited = Engines.NewLimitedJint();
        foreach (SmoltLang each in new[] { smolt, smoltLimited })
        {
            each.Run(Engines.Read(Case + ".smolt"));
            Engines.Check(each);
        }

        foreach (Engine each in new[] { jint, jintLimited })
            each.Execute(Engines.Read(Case + ".js"));

        Engines.Same(Case, Smolt_limited(), Jint_limited().ToObject());
    }

    [Benchmark(Baseline = true)]
    public Jint.Native.JsValue Jint_none() => jint.Invoke("run");

    [Benchmark]
    public Jint.Native.JsValue Jint_limited() => jintLimited.Invoke("run");

    [Benchmark]
    public object? Smolt_none() => smolt.Call("run");

    [Benchmark]
    public object? Smolt_limited() => smoltLimited.Call("run");
}
