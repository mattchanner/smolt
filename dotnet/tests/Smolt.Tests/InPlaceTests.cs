namespace Smolt.Tests;

/// <summary>
/// Running in place (<see cref="SmoltLang.RunInPlace"/>), as in a browser: on the caller's thread
/// rather than a script thread, with a call depth the smaller stack holds.
/// </summary>
public class InPlaceTests
{
    private readonly StringWriter output = new(),
        errors = new();

    private SmoltLang InPlace() =>
        new(output, errors, new StringReader("typed\n")) { RunInPlace = true };

    [Fact]
    public void Runs_off_the_callers_thread_unless_in_place()
    {
        Assert.False(new SmoltLang().RunInPlace);
        int caller = Environment.CurrentManagedThreadId;

        SmoltLang threaded = new(output, errors);
        threaded.SetGlobal("thread", () => Environment.CurrentManagedThreadId);
        threaded.Run("print(thread())");
        Assert.NotEqual($"{caller}", output.ToString().Trim());

        output.GetStringBuilder().Clear();
        SmoltLang inPlace = InPlace();
        inPlace.SetGlobal("thread", () => Environment.CurrentManagedThreadId);
        inPlace.Run("print(thread())");
        Assert.Equal($"{caller}", output.ToString().Trim());
    }

    [Fact]
    public void Calls_and_evaluations_run_in_place()
    {
        SmoltLang smolt = InPlace();
        smolt.SetGlobal("thread", () => Environment.CurrentManagedThreadId);
        smolt.Run("fun add(a, b) { return a + b }\nfun where() { return thread() }");

        Assert.Equal(5m, smolt.Call("add", 2, 3));
        Assert.Equal(Environment.CurrentManagedThreadId, smolt.Call<int>("where"));
        Assert.Equal(7m, smolt.Evaluate("add(3, 4)"));
        Assert.Equal("typed", smolt.Evaluate("input()"));
    }

    [Fact]
    public async Task Async_calls_in_place_have_finished_when_they_return()
    {
        SmoltLang smolt = InPlace();
        int caller = Environment.CurrentManagedThreadId;
        smolt.SetGlobal("thread", () => Environment.CurrentManagedThreadId);

        Task run = smolt.RunAsync("fun where() { return thread() }\nprint(\"ran\")");
        Assert.True(run.IsCompletedSuccessfully);
        await run;
        Assert.Equal("ran", output.ToString().Trim());

        Task<int> call = smolt.CallAsync<int>("where");
        Assert.True(call.IsCompletedSuccessfully);
        Assert.Equal(caller, await call);

        Task<object?> evaluation = smolt.EvaluateAsync("1 + 2");
        Assert.True(evaluation.IsCompletedSuccessfully);
        Assert.Equal(3m, await evaluation);

        Task failing = smolt.CallAsync("missing");
        Assert.True(failing.IsFaulted);
        await Assert.ThrowsAsync<ScriptException>(() => failing);
    }

    [Fact]
    public void Another_run_while_one_is_in_place_is_refused()
    {
        SmoltLang smolt = InPlace();
        smolt.SetGlobal("again", () => smolt.Run("print(1)"));

        smolt.Run("again()");

        Assert.Contains("already running", smolt.Diagnostics.Single().Message);
    }

    [Fact]
    public void Deep_recursion_in_place_stops_at_the_lower_depth()
    {
        SmoltLang smolt = InPlace();
        Assert.Equal(SmoltLang.InPlaceMaxCallDepth, smolt.MaxCallDepth);

        smolt.Run("fun f(n) {\n  return f(n + 1)\n}\nf(0)");

        Diagnostic error = smolt.Diagnostics.Single();
        Assert.Equal("Stack overflow.", error.Message);
        Assert.Equal(
            SmoltLang.InPlaceMaxCallDepth + 1 - ScriptStackFrame.Most,
            error.OmittedFrames
        );

        // A depth the default allows but in place doesn't.
        smolt.Run("fun down(n) { return n == 0 ? 0 : 1 + down(n - 1) }\nprint(down(300))");
        Assert.Equal("Stack overflow.", smolt.Diagnostics.Single().Message);
        smolt.Run("fun down(n) { return n == 0 ? 0 : 1 + down(n - 1) }\nprint(down(200))");
        Assert.Empty(smolt.Diagnostics);
        Assert.Equal("200", output.ToString().Trim());
    }

    [Fact]
    public void The_call_depth_is_a_setting()
    {
        SmoltLang smolt = new(output, errors);
        Assert.Equal(SmoltLang.DefaultMaxCallDepth, smolt.MaxCallDepth);
        Assert.Equal(10_000, SmoltLang.DefaultMaxCallDepth);

        smolt.RunInPlace = true;
        Assert.Equal(SmoltLang.InPlaceMaxCallDepth, smolt.MaxCallDepth);
        smolt.RunInPlace = false;
        Assert.Equal(SmoltLang.DefaultMaxCallDepth, smolt.MaxCallDepth);

        smolt.MaxCallDepth = 20;
        smolt.RunInPlace = true;
        Assert.Equal(20, smolt.MaxCallDepth);
        Assert.Throws<ArgumentOutOfRangeException>(() => smolt.MaxCallDepth = 0);

        smolt.Run("fun down(n) { return n == 0 ? 0 : 1 + down(n - 1) }\nprint(down(15))");
        Assert.Empty(smolt.Diagnostics);
        smolt.Run("print(down(25))");
        Assert.Equal("Stack overflow.", smolt.Diagnostics.Single().Message);
    }

    [Fact]
    public void A_lower_depth_applies_on_a_script_thread_too()
    {
        SmoltLang smolt = new(output, errors) { MaxCallDepth = 30 };

        smolt.Run("fun f(n) { return f(n + 1) }\nf(0)");

        Diagnostic error = smolt.Diagnostics.Single();
        Assert.Equal("Stack overflow.", error.Message);
        Assert.Equal(31, error.StackTrace.Count);
    }

    public static TheoryData<string> Scripts =>
        new()
        {
            "print(\"hello\")\nfor (let i in range(3)) print(i * 2)",
            "class A { init(n) { self.n = n } twice { return self.n * 2 } }\nprint(A(4).twice)",
            "let xs = [3, 1, 2].sort((a, b) => a - b)\nprint(xs |> str)",
            "fun f(x) {\n  return x / nil\n}\nf(1)",
            "try { throw \"no\" } catch (e) { print(e) } finally { print(\"done\") }",
            "let = 1",
            "print(undeclared)",
            "while (true) {}",
            "let n = 0\nwhile (true) n++",
            "while (true) print(\"line\")",
            "let s = \"x\"\nwhile (true) s = s + s",
            "print(input())",
        };

    [Theory]
    [MemberData(nameof(Scripts))]
    public void A_run_in_place_does_what_it_does_on_a_script_thread(string script)
    {
        (string Output, string Errors, string Diagnostics) Run(bool inPlace)
        {
            StringWriter printed = new(),
                failed = new();
            SmoltLang smolt = new(printed, failed, new StringReader("typed\n"))
            {
                RunInPlace = inPlace,
                MaxSteps = 100_000,
                MaxOutput = 2_000,
                MaxMemory = 64L * 1024 * 1024,
            };
            smolt.Run(script);
            return (
                printed.ToString(),
                failed.ToString(),
                string.Join("\n", smolt.Diagnostics.Select(d => $"{d.Line}:{d.Column} {d.Message}"))
            );
        }

        Assert.Equal(Run(inPlace: false), Run(inPlace: true));
    }

    // A browser's timers wait for the event loop, which a script running in place never gives
    // back, so these tests run with timers that never fire, as a browser's don't.
    private SmoltLang WithoutTimers() =>
        new(output, errors)
        {
            RunInPlace = true,
            TimersFire = false,
            Timeout = TimeSpan.FromMilliseconds(200),
        };

    [Fact]
    public void The_timeout_stops_a_loop_when_timers_cannot_fire()
    {
        SmoltLang smolt = WithoutTimers();

        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        smolt.Run("while (true) {}");

        Assert.InRange(clock.ElapsedMilliseconds, 150, 5000);
        Assert.Equal("The script took longer than 200 ms.", smolt.Diagnostics.Single().Message);
    }

    [Fact]
    public void The_timeout_stops_a_sleep_when_timers_cannot_fire()
    {
        SmoltLang smolt = WithoutTimers();

        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        smolt.Run("sleep(30)");

        Assert.InRange(clock.ElapsedMilliseconds, 150, 5000);
        Assert.Equal("The script took longer than 200 ms.", smolt.Diagnostics.Single().Message);
    }

    [Fact]
    public void The_timeout_applies_to_each_call_when_timers_cannot_fire()
    {
        SmoltLang smolt = WithoutTimers();
        smolt.Run("fun spin() { while (true) {} }\nfun quick() { return 1 }");

        Assert.Equal(1m, smolt.Call("quick"));
        Assert.Equal(
            "The script took longer than 200 ms.",
            Assert.Throws<ScriptException>(() => smolt.Call("spin")).Diagnostics.Single().Message
        );
        Assert.Equal(1m, smolt.Call("quick"));
    }
}
