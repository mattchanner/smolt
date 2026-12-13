using System.Diagnostics;
using Smolt.Runtime;

namespace Smolt.Tests;

/// <summary>Running and calling scripts without blocking the host, and async module functions.</summary>
public class AsyncHostingTests
{
    private readonly StringWriter output = new(), errors = new();

    private SmoltLang Create() => new(output, errors);

    [Fact]
    public async Task RunAsync_returns_before_the_script_finishes()
    {
        SmoltLang smolt = Create();
        TaskCompletionSource gate = new();
        smolt.SetGlobal("waitForHost", () => gate.Task.Wait());

        Task run = smolt.RunAsync("waitForHost()\nprint(\"done\")");

        Assert.False(run.IsCompleted);
        Assert.Throws<InvalidOperationException>(() => smolt.Run("print(1)"));
        gate.SetResult();
        await run;

        Assert.Equal("done", output.ToString().Trim());
        Assert.False(smolt.HasRuntimeError);
    }

    [Fact]
    public async Task RunAsync_reports_errors_as_Run_does()
    {
        SmoltLang smolt = Create();

        await smolt.RunAsync("let x = 1\nx()");

        Assert.Equal(2, smolt.Diagnostics.Single().Line);
    }

    [Fact]
    public async Task Calls_and_evaluations_can_be_awaited()
    {
        SmoltLang smolt = Create();
        await smolt.RunAsync("fun total(a, b) { return a + b }\nfun fail() { throw \"no\" }");

        Assert.Equal(5m, await smolt.CallAsync("total", 2, 3));
        Assert.Equal(7, await smolt.CallAsync<int>("total", 3, 4));
        Assert.Equal("hi", await smolt.EvaluateAsync<string>("\"h\" + \"i\""));
        Assert.Equal("no", (await Assert.ThrowsAsync<ScriptException>(() => smolt.CallAsync("fail"))).Diagnostics.Single().Message);

        // Each finishes before the next starts, so they can follow one another straight away.
        for (int i = 0; i < 20; i++)
            Assert.Equal(i * 2m, await smolt.EvaluateAsync($"{i} * 2"));
    }

    [Fact]
    public async Task A_call_can_be_cancelled()
    {
        SmoltLang smolt = Create();
        await smolt.RunAsync("fun spin() { while (true) {} }");
        using CancellationTokenSource stop = new(100);

        ScriptException error = await Assert.ThrowsAsync<ScriptException>(() => smolt.CallAsync("spin", stop.Token));

        Assert.Equal("Execution cancelled.", error.Message);
    }

    [Fact]
    public void A_function_that_returns_a_task_is_awaited()
    {
        SmoltLang smolt = Create();
        smolt.SetGlobal("lookup", async (string key) =>
        {
            await Task.Delay(20);
            return key.ToUpperInvariant();
        });
        List<string> saved = [];
        smolt.SetGlobal("save", async (string text) =>
        {
            await Task.Delay(20);
            saved.Add(text);
        });
        smolt.SetGlobal("broken", async () =>
        {
            await Task.Delay(1);
            throw new Smolt.Modules.ScriptError("the lookup service is down");
        });

        smolt.Run("""
            print(lookup("abc"))
            print(save("x"))
            try { broken() } catch (e) { print(e) }
            """);

        Assert.False(smolt.HasRuntimeError, errors.ToString());
        Assert.Equal(["ABC", "nil", "the lookup service is down"], output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')));
        Assert.Equal(["x"], saved);
    }

    [Fact]
    public void A_task_that_never_ends_is_stopped_by_the_timeout()
    {
        SmoltLang smolt = Create();
        smolt.Timeout = TimeSpan.FromMilliseconds(300);
        smolt.SetGlobal("hang", () => Task.Delay(Timeout.Infinite));

        Stopwatch clock = Stopwatch.StartNew();
        smolt.Run("hang()");

        Assert.InRange(clock.ElapsedMilliseconds, 200, 5000);
        Assert.Equal("The script took longer than 300 ms.", smolt.Diagnostics.Single().Message);
    }

    [Fact]
    public void The_editor_sees_what_a_task_gives()
    {
        NativeMethod method = NativeModules.FunctionOf("lookup", async (string key) => { await Task.Yield(); return key; });

        Assert.Equal(ResultKind.String, method.Returns);
        Assert.Null(method.ReturnsObject);
    }
}
