using System.Diagnostics;

namespace Smolt.Tests;

/// <summary>A host limiting how long a script runs, how many steps it takes and how much it writes.</summary>
public class LimitTests
{
    private readonly StringWriter output = new(),
        errors = new();

    private SmoltLang Create() => new(output, errors);

    [Fact]
    public void A_script_that_runs_too_long_is_stopped()
    {
        SmoltLang smolt = Create();
        smolt.Timeout = TimeSpan.FromMilliseconds(200);

        Stopwatch clock = Stopwatch.StartNew();
        smolt.Run(
            """
            let n = 0
            while (true) {
              try { n++ } catch (e) { print("caught") } finally { print("finally") }
            }
            """
        );

        Assert.InRange(clock.ElapsedMilliseconds, 150, 5000);
        Assert.Equal("The script took longer than 200 ms.", smolt.Diagnostics.Single().Message);
        Assert.DoesNotContain("caught", output.ToString());
    }

    [Fact]
    public void The_timeout_stops_a_module_that_is_waiting()
    {
        SmoltLang smolt = Create();
        smolt.Timeout = TimeSpan.FromSeconds(1);
        smolt.SetGlobal("wait", (Smolt.Modules.IScriptContext script) =>
            Task.Delay(30_000, script.Cancellation).Wait(script.Cancellation)
        );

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
        Assert.Equal(
            "The script took longer than 300 ms.",
            Assert.Throws<ScriptException>(() => smolt.Call("spin")).Diagnostics.Single().Message
        );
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

        smolt.Run(
            """
            print("0123456789")
            print("0123456789")
            print("never")
            """
        );

        Assert.StartsWith("0123456789", output.ToString());
        Assert.DoesNotContain("never", output.ToString());
        Assert.Equal(
            "The script wrote more than 20 characters.",
            smolt.Diagnostics.Single().Message
        );
        Assert.Equal(2, smolt.Diagnostics.Single().Line);
    }

    [Fact]
    public void Limits_are_off_unless_set()
    {
        SmoltLang smolt = Create();
        smolt.Run("for (let i in range(100000)) {}\nprint(\"x\".repeat(100000).length)");

        Assert.False(smolt.HasRuntimeError, errors.ToString());
    }

    // ---- Memory ----

    private const long MB = 1024 * 1024;

    [Theory]
    [InlineData("let xs = range(10000000)", 1, 24)]
    [InlineData("let s = \"x\".repeat(100000000)", 1, 29)]
    [InlineData("let s = \"7\".padStart(100000000, \"0\")", 1, 36)]
    public void A_native_that_would_build_too_large_a_value_stops_before_it_does(
        string source,
        int line,
        int column
    )
    {
        SmoltLang smolt = Create();
        smolt.MaxMemory = 50 * MB;

        Stopwatch clock = Stopwatch.StartNew();
        smolt.Run(source);

        Diagnostic error = smolt.Diagnostics.Single();
        Assert.Equal("The script used more than 50 MB.", error.Message);
        Assert.Equal((line, column), (error.Line, error.Column));
        Assert.True(clock.ElapsedMilliseconds < 5000, $"took {clock.ElapsedMilliseconds} ms");
    }

    [Theory]
    [InlineData("let xs = range(500000)\nlet ys = xs + xs + xs + xs + xs + xs + xs + xs")]
    [InlineData(
        "let xs = range(500000)\nlet ys = [...xs, ...xs, ...xs, ...xs, ...xs, ...xs, ...xs, ...xs]"
    )]
    [InlineData("let s = \"x\".repeat(4000000)\nlet t = [s, s, s, s].join(\",\")")]
    [InlineData("let s = \"x\".repeat(4000000)\nlet t = s + s + s + s")]
    public void Joining_lists_and_strings_is_checked_before_it_allocates(string source)
    {
        SmoltLang smolt = Create();
        smolt.MaxMemory = 40 * MB;

        smolt.Run(source);

        Diagnostic error = smolt.Diagnostics.Single();
        Assert.Equal("The script used more than 40 MB.", error.Message);
        Assert.Equal(2, error.Line);
    }

    [Fact]
    public void Reading_a_large_file_is_checked_before_it_is_read()
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            "smolt-memory-" + Guid.NewGuid().ToString("N") + ".txt"
        );
        File.WriteAllText(path, new string('x', 3_000_000));
        try
        {
            SmoltLang smolt = Create();
            smolt.MaxMemory = 4 * MB;
            smolt.SetGlobal("path", path);

            smolt.Run("let text = File.read(path)");
            Assert.Equal("The script used more than 4 MB.", smolt.Diagnostics.Single().Message);

            smolt.MaxMemory = 64 * MB;
            smolt.Run("let text = File.read(path)\nlet lines = File.lines(path)");
            Assert.False(smolt.HasRuntimeError, errors.ToString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_host_function_can_reserve_memory_before_it_allocates()
    {
        SmoltLang smolt = Create();
        smolt.MaxMemory = 20 * MB;
        int allocated = 0;
        smolt.SetGlobal("grid", (Smolt.Modules.IScriptContext script, int width, int height) =>
        {
            script.Reserve((long)width * height * sizeof(int));
            allocated++;
            return width * height;
        });

        smolt.Run("print(grid(10, 10))\ngrid(20000, 20000)");

        Assert.Equal(1, allocated);
        Diagnostic error = smolt.Diagnostics.Single();
        Assert.Equal("The script used more than 20 MB.", error.Message);
        Assert.Equal(2, error.Line);
    }

    [Fact]
    public void Reserving_without_a_memory_limit_does_nothing()
    {
        SmoltLang smolt = Create();
        smolt.SetGlobal("big", (Smolt.Modules.IScriptContext script) =>
        {
            script.Reserve(long.MaxValue);
            return 1;
        });

        smolt.Run("print(big())");

        Assert.Empty(smolt.Diagnostics);
    }

    [Fact]
    public void Memory_allocated_step_by_step_stops_the_script_and_cant_be_caught()
    {
        SmoltLang smolt = Create();
        smolt.MaxMemory = 20 * MB;

        smolt.Run(
            """
            let kept = []
            try {
              while (true) { kept.add("item ${kept.count}") }
            } catch (e) {
              print("caught")
            } finally {
              print("finally")
            }
            """
        );

        Diagnostic error = smolt.Diagnostics.Single();
        Assert.Equal("The script used more than 20 MB.", error.Message);
        Assert.Equal(3, error.Line);
        Assert.Equal("", output.ToString());
    }

    [Fact]
    public void The_memory_limit_counts_allocation_not_memory_kept()
    {
        SmoltLang smolt = Create();
        smolt.MaxMemory = 20 * MB;

        // Each pass drops what the last one made, but what was allocated still counts.
        smolt.Run("for (let i in range(1000)) { let s = \"x\".repeat(100000) }");

        Assert.Equal("The script used more than 20 MB.", smolt.Diagnostics.Single().Message);
    }

    [Fact]
    public void An_empty_endless_loop_allocates_nothing_so_the_step_limit_stops_it()
    {
        SmoltLang smolt = Create();
        smolt.MaxSteps = 3_000_000;
        smolt.MaxMemory = 1 * MB;

        smolt.Run("while (true) {}");

        Assert.Equal(
            "The script took more than 3,000,000 steps.",
            smolt.Diagnostics.Single().Message
        );
    }

    [Fact]
    public void Counting_loops_allocate_nothing_for_their_numbers()
    {
        SmoltLang smolt = Create();
        smolt.MaxMemory = 1 * MB;

        smolt.Run(
            """
            let sum = 0
            for (let i = 0; i < 2000000; i++) {
              if (i % 3 == 0) continue
              sum = sum + i * 2 - 1
            }
            let j = 0
            while (true) {
              j += 1
              if (j >= 1000000) break
            }
            print(sum + j)
            """
        );

        Assert.Empty(smolt.Diagnostics);
        Assert.Equal("2666665000001\n", output.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void The_memory_limit_applies_to_each_run_and_call()
    {
        SmoltLang smolt = Create();
        smolt.MaxMemory = 10 * MB;
        smolt.Run("fun make(n) { return \"x\".repeat(n).length }");

        for (int i = 0; i < 5; i++)
            Assert.Equal(1_000_000, smolt.Call<int>("make", 1_000_000));

        ScriptException error = Assert.Throws<ScriptException>(() => smolt.Call("make", 6_000_000));
        Assert.Equal("The script used more than 10 MB.", error.Diagnostics.Single().Message);
        Assert.Equal(1, error.Diagnostics.Single().Line);
        Assert.Equal(1_000_000, smolt.Call<int>("make", 1_000_000));
    }

    [Fact]
    public void A_limit_that_isnt_a_whole_number_of_megabytes_is_given_in_bytes()
    {
        SmoltLang smolt = Create();
        smolt.MaxMemory = 1_500_000;

        smolt.Run("let s = \"x\".repeat(1000000)");

        Assert.Equal(
            "The script used more than 1,500,000 bytes.",
            smolt.Diagnostics.Single().Message
        );
    }

    // ---- Where a limit stopped the script ----

    [Fact]
    public void A_step_limit_names_the_loop_that_was_running()
    {
        SmoltLang smolt = Create();
        smolt.MaxSteps = 100;

        smolt.Run("let n = 0\n\n  while (true) { n++ }");

        Diagnostic error = smolt.Diagnostics.Single();
        Assert.Equal((3, 3), (error.Line, error.Column));
        Assert.Equal("The script took more than 100 steps.\n[line 3]", error.ToString());
    }

    [Fact]
    public void A_step_limit_reached_by_a_call_names_the_call()
    {
        SmoltLang smolt = Create();
        smolt.MaxSteps = 50;

        smolt.Run("fun f(n) {\n  return n == 0 ? 0 : f(n - 1)\n}\nf(100)");

        Diagnostic error = smolt.Diagnostics.Single();
        Assert.Equal((2, 30), (error.Line, error.Column)); // the call's closing parenthesis
    }

    [Fact]
    public void A_timeout_in_a_function_the_host_called_names_the_loop()
    {
        SmoltLang smolt = Create();
        smolt.Timeout = TimeSpan.FromMilliseconds(100);
        smolt.Run("fun spin() {\n  for (let i = 0; ; i++) {}\n}");

        ScriptException error = Assert.Throws<ScriptException>(() => smolt.Call("spin"));

        Assert.Equal((2, 3), (error.Diagnostics.Single().Line, error.Diagnostics.Single().Column));
        Assert.Equal("spin", error.ScriptStackTrace.Single().Function);
    }

    [Fact]
    public void A_timeout_while_a_module_waits_names_the_call()
    {
        SmoltLang smolt = Create();
        smolt.Timeout = TimeSpan.FromMilliseconds(200);
        smolt.SetGlobal("wait", (Smolt.Modules.IScriptContext script) =>
            Task.Delay(30_000, script.Cancellation).Wait(script.Cancellation)
        );

        smolt.Run("print(1)\nwait()");

        Diagnostic error = smolt.Diagnostics.Single();
        Assert.Equal("The script took longer than 200 ms.", error.Message);
        Assert.Equal(2, error.Line);
    }
}
