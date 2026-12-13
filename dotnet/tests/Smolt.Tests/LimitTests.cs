using System.Diagnostics;

namespace Smolt.Tests;

/// <summary>A host limiting how long a script runs, how many steps it takes and how much it writes.</summary>
public class LimitTests
{
    private readonly StringWriter output = new(), errors = new();

    private SmoltLang Create() => new(output, errors);

    [Fact]
    public void A_script_that_runs_too_long_is_stopped()
    {
        SmoltLang smolt = Create();
        smolt.Timeout = TimeSpan.FromMilliseconds(200);

        Stopwatch clock = Stopwatch.StartNew();
        smolt.Run("""
            let n = 0
            while (true) {
              try { n++ } catch (e) { print("caught") } finally { print("finally") }
            }
            """);

        Assert.InRange(clock.ElapsedMilliseconds, 150, 5000);
        Assert.Equal("The script took longer than 200 ms.", smolt.Diagnostics.Single().Message);
        Assert.DoesNotContain("caught", output.ToString());
    }

    [Fact]
    public void The_timeout_stops_a_module_that_is_waiting()
    {
        SmoltLang smolt = Create();
        smolt.Timeout = TimeSpan.FromSeconds(1);
        smolt.SetGlobal("wait", (Smolt.Modules.IScriptContext script) => Task.Delay(30_000, script.Cancellation).Wait(script.Cancellation));

        Stopwatch clock = Stopwatch.StartNew();
        smolt.Run("wait()");

        Assert.InRange(clock.ElapsedMilliseconds, 500, 10_000);
        Assert.Equal("The script took longer than 1 second.", smolt.Diagnostics.Single().Message);
    }

    [Fact]
    public void The_timeout_applies_to_each_run_and_call()
    {
        SmoltLang smolt = Create();
        smolt.Timeout = TimeSpan.FromMilliseconds(300);
        smolt.Run("fun spin() { while (true) {} }\nfun quick() { return 1 }");

        Assert.False(smolt.HasRuntimeError);
        Assert.Equal(1m, smolt.Call("quick"));
        Assert.Equal("The script took longer than 300 ms.", Assert.Throws<ScriptException>(() => smolt.Call("spin")).Message);
        Assert.Equal(1m, smolt.Call("quick"));
    }

    [Fact]
    public void A_cancelled_run_still_says_so()
    {
        SmoltLang smolt = Create();
        smolt.Timeout = TimeSpan.FromSeconds(30);
        using CancellationTokenSource stop = new(100);

        smolt.Run("while (true) {}", stop.Token);

        Assert.Equal("Execution cancelled.", smolt.Diagnostics.Single().Message);
    }

    [Fact]
    public void Steps_count_loop_passes_and_calls()
    {
        SmoltLang smolt = Create();
        smolt.MaxSteps = 1000;

        smolt.Run("for (let i in range(500)) {}\nprint(\"fits\")");
        Assert.False(smolt.HasRuntimeError, errors.ToString());

        smolt.Run("fun f(n) { return n == 0 ? 0 : f(n - 1) }\nf(5000)");
        Assert.Equal("The script took more than 1,000 steps.", smolt.Diagnostics.Single().Message);

        smolt.Run("try { while (true) {} } catch (e) { print(\"caught\") }");
        Assert.Equal("The script took more than 1,000 steps.", smolt.Diagnostics.Single().Message);
        Assert.DoesNotContain("caught", output.ToString());
    }

    [Fact]
    public void Output_past_the_limit_stops_the_script()
    {
        SmoltLang smolt = Create();
        smolt.MaxOutput = 20;

        smolt.Run("""
            print("0123456789")
            print("0123456789")
            print("never")
            """);

        Assert.StartsWith("0123456789", output.ToString());
        Assert.DoesNotContain("never", output.ToString());
        Assert.Equal("The script wrote more than 20 characters.", smolt.Diagnostics.Single().Message);
        Assert.Equal(2, smolt.Diagnostics.Single().Line);
    }

    [Fact]
    public void Limits_are_off_unless_set()
    {
        SmoltLang smolt = Create();
        smolt.Run("for (let i in range(100000)) {}\nprint(\"x\".repeat(100000).length())");

        Assert.False(smolt.HasRuntimeError, errors.ToString());
    }
}
