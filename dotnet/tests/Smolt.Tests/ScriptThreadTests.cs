using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Smolt.Runtime;

namespace Smolt.Tests;

/// <summary>These count the shared script threads, so nothing else may run beside them.</summary>
[CollectionDefinition(nameof(ScriptThreadTests), DisableParallelization = true)]
public sealed class ScriptThreadCollection;

/// <summary>Runs reuse the shared large-stack threads instead of starting one each.</summary>
[Collection(nameof(ScriptThreadTests))]
public sealed class ScriptThreadTests
{
    private readonly StringWriter output = new(),
        errors = new();

    private SmoltLang Create() => new(output, errors) { Locator = new ModuleLocator(null, []) };

    [Fact]
    public async Task Many_runs_calls_and_evaluations_reuse_one_thread()
    {
        HashSet<Thread> threads = [];
        SmoltLang smolt = Create();
        smolt.SetGlobal("note", () =>
        {
            lock (threads)
                threads.Add(Thread.CurrentThread);
        });
        SmoltScript script = SmoltLang.Compile("note()\nfun f() { note(); return 1 }");

        for (int i = 0; i < 300; i++)
        {
            smolt.Run(script);
            smolt.Call("f");
            smolt.Evaluate<double>("f()");
            await smolt.RunAsync(script);
            await smolt.CallAsync("f");
            await smolt.EvaluateAsync<double>("f()");
        }

        Assert.False(smolt.HasError || smolt.HasRuntimeError, errors.ToString());
        Assert.DoesNotContain(Thread.CurrentThread, threads);
        Assert.Single(threads);
    }

    [Fact]
    public void Many_SmoltLangs_dont_leave_many_threads()
    {
        int before = ScriptThreads.Alive;

        for (int i = 0; i < 2000; i++)
        {
            SmoltLang smolt = Create();
            smolt.Run("let x = 1");
            smolt.Check("let y = x");
        }

        Assert.InRange(ScriptThreads.Alive, 0, before + 1);
    }

    [Fact]
    public async Task Runs_at_the_same_time_get_threads_of_their_own_which_end_when_idle()
    {
        TimeSpan idleTimeout = ScriptThreads.IdleTimeout;
        ScriptThreads.IdleTimeout = TimeSpan.FromMilliseconds(200);
        try
        {
            const int count = 20;
            using Barrier together = new(count);
            ConcurrentBag<Thread> threads = [];
            Task[] runs = Enumerable
                .Range(0, count)
                .Select(_ =>
                {
                    SmoltLang smolt = Create();
                    smolt.SetGlobal("meet", () =>
                    {
                        threads.Add(Thread.CurrentThread);
                        Assert.True(
                            together.SignalAndWait(TimeSpan.FromSeconds(30)),
                            "The runs didn't all run at once."
                        );
                    });
                    return smolt.RunAsync("meet()");
                })
                .ToArray();

            await Task.WhenAll(runs);
            Assert.Equal(count, threads.Distinct().Count());

            Stopwatch clock = Stopwatch.StartNew();
            while (
                threads.Any(thread => thread.IsAlive) && clock.Elapsed < TimeSpan.FromSeconds(10)
            )
                await Task.Delay(50);

            Assert.DoesNotContain(threads, thread => thread.IsAlive);
        }
        finally
        {
            ScriptThreads.IdleTimeout = idleTimeout;
        }
    }

    [Fact]
    public async Task Many_callers_at_once_each_get_their_own_answers()
    {
        // Each caller hands calls to a script thread that spins a moment for its next call,
        // so mix waiting calls with async ones from the same callers and check none go astray.
        const int callers = 16,
            calls = 2000;
        Task[] work = Enumerable
            .Range(0, callers)
            .Select(caller =>
                Task.Factory.StartNew(
                        async () =>
                        {
                            SmoltLang smolt = Create();
                            smolt.Run("fun twice(n) { return n * 2 }");
                            for (int i = 0; i < calls; i++)
                            {
                                int n = caller * calls + i;
                                Assert.Equal(n * 2, smolt.Call<int>("twice", n));
                                if (i % 50 == 0)
                                    Assert.Equal(n * 2, await smolt.CallAsync<int>("twice", n));
                            }
                        },
                        TaskCreationOptions.LongRunning
                    )
                    .Unwrap()
            )
            .ToArray();

        await Task.WhenAll(work).WaitAsync(TimeSpan.FromMinutes(2));
    }

    [Fact]
    public async Task A_thread_held_for_its_caller_still_ends_when_idle()
    {
        TimeSpan idleTimeout = ScriptThreads.IdleTimeout;
        ScriptThreads.IdleTimeout = TimeSpan.FromMilliseconds(200);
        try
        {
            Thread? used = null;
            SmoltLang smolt = Create();
            smolt.SetGlobal("note", () => used = Thread.CurrentThread);
            smolt.Run("fun f() { note(); return 1 }");
            smolt.Call("f");

            Stopwatch clock = Stopwatch.StartNew();
            while (used!.IsAlive && clock.Elapsed < TimeSpan.FromSeconds(10))
                await Task.Delay(50);

            Assert.False(used.IsAlive);
            Assert.Equal(1, smolt.Call<int>("f"));
        }
        finally
        {
            ScriptThreads.IdleTimeout = idleTimeout;
        }
    }

    [Fact]
    public void Deep_recursion_is_still_a_stack_overflow_on_a_reused_thread()
    {
        HashSet<Thread> threads = [];
        SmoltLang smolt = Create();
        smolt.SetGlobal("note", () =>
        {
            threads.Add(Thread.CurrentThread);
        });

        for (int i = 0; i < 3; i++)
        {
            smolt.Run("note()\nfun f(n) { return f(n + 1) }\nf(0)");
            Assert.Equal("Stack overflow.", smolt.Diagnostics.Single().Message);
        }

        // Well short of the limit, but far deeper than a default 1 MB stack allows.
        smolt.Run("fun g(n) { if (n == 0) return 0; return 1 + g(n - 1) }\nlet depth = g(9000)");
        Assert.False(smolt.HasRuntimeError, errors.ToString());
        Assert.Equal(9000, smolt.GetGlobal<int>("depth"));
        Assert.Single(threads);
    }

    [Fact]
    public async Task Timeouts_and_cancellation_still_stop_runs_on_a_reused_thread()
    {
        SmoltLang smolt = Create();
        smolt.Timeout = TimeSpan.FromMilliseconds(100);
        for (int i = 0; i < 3; i++)
        {
            smolt.Run("while (true) {}");
            Assert.Equal("The script took longer than 100 ms.", smolt.Diagnostics.Single().Message);
        }

        smolt.Timeout = null;
        using CancellationTokenSource stop = new();
        Task run = smolt.RunAsync("while (true) {}", stop.Token);
        await Task.Delay(50);
        stop.Cancel();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Execution cancelled.", smolt.Diagnostics.Single().Message);

        smolt.Run("let after = 1");
        Assert.False(smolt.HasRuntimeError, errors.ToString());
    }

    [Fact]
    public async Task Errors_on_the_script_thread_reach_the_caller()
    {
        SmoltLang smolt = Create();
        smolt.Run("fun fail() { throw \"boom\" }\nfun ok() { return 2 }");

        for (int i = 0; i < 3; i++)
        {
            Assert.StartsWith(
                "boom",
                Assert.Throws<ScriptException>(() => smolt.Call("fail")).Message
            );
            Assert.StartsWith(
                "boom",
                (await Assert.ThrowsAsync<ScriptException>(() => smolt.CallAsync("fail"))).Message
            );
            Assert.Equal(2.0, smolt.Call<double>("ok"));
        }

        // An exception that isn't the script's own comes back as it was thrown.
        Exception thrown = Assert.ThrowsAny<Exception>(() => SmoltLang.Analyze(null!));
        Assert.IsNotType<ScriptException>(thrown);
        Assert.Contains(nameof(SmoltLang.Analyze), thrown.StackTrace);
    }

    private static readonly AsyncLocal<string?> Ambient = new();

    [Fact]
    public void A_run_sees_the_callers_culture_and_async_locals_and_leaves_none_behind()
    {
        List<(string? Ambient, string Culture)> seen = [];
        SmoltLang smolt = Create();
        smolt.SetGlobal("look", () =>
        {
            seen.Add((Ambient.Value, CultureInfo.CurrentCulture.Name));
            Ambient.Value = "left behind";
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        });

        CultureInfo culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Ambient.Value = "from the caller";
            smolt.Run("look()");

            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Ambient.Value = null;
            smolt.Run("look()");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        Assert.Equal([("from the caller", "fr-FR"), (null, "")], seen);
    }
}
