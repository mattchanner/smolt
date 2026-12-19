using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using Smolt.Benchmarks;

// dotnet run -c Release --project dotnet/benchmarks/Smolt.Benchmarks -- --filter *
//   runs everything; --filter *Host* one class. "--check" runs only the cross-checks: each
//   benchmark's setup, which fails unless Smolt and Jint give the same answers.
if (args is ["--check"])
{
    foreach (string name in ScriptBenchmarks.AllCases)
    {
        ScriptBenchmarks script = new() { Case = name };
        script.Setup();
        Console.WriteLine($"{name, -12} both give {Engines.Show(script.Smolt())}");
    }

    new HostBenchmarks().Setup();
    Console.WriteLine("host         same answers");
    StartupBenchmarks startup = new();
    startup.Setup();
    startup.Cleanup();
    Console.WriteLine("startup      same answers");
    foreach (string name in new[] { "fib", "loops", "objects" })
        new LimitsBenchmarks { Case = name }.Setup();
    Console.WriteLine("limits       same answers");
    return;
}

BenchmarkSwitcher.FromAssembly(typeof(ScriptBenchmarks).Assembly).Run(args, new BenchmarkConfig());

namespace Smolt.Benchmarks
{
    /// <summary>
    /// One job for every benchmark: the default toolchain in Release, with allocations measured
    /// (on every thread, so the script thread's count too), and results grouped by category so
    /// each Smolt row sits beside the Jint row it is compared with.
    /// </summary>
    public sealed class BenchmarkConfig : ManualConfig
    {
        public BenchmarkConfig()
        {
            AddJob(Job.Default.WithWarmupCount(5).WithIterationCount(15));
            AddDiagnoser(MemoryDiagnoser.Default);
            AddColumn(CategoriesColumn.Default);
            AddLogicalGroupRules(
                BenchmarkLogicalGroupRule.ByCategory,
                BenchmarkLogicalGroupRule.ByParams
            );
            Add(DefaultConfig.Instance);
        }
    }
}
