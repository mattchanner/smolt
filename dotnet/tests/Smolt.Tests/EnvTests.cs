namespace Smolt.Tests;

/// <summary>Env.get, Env.set, Env.args and standard input.</summary>
public sealed class EnvTests : IDisposable
{
    private readonly string name = "SMOLT_TEST_" + Guid.NewGuid().ToString("N");

    public void Dispose() => System.Environment.SetEnvironmentVariable(name, null);

    [Fact]
    public void Get_reads_a_variable_or_gives_the_default()
    {
        System.Environment.SetEnvironmentVariable(name, "secret");

        RunResult result = SmoltRunner.RunOnce(
            $"""
            print(Env.get("{name}"));
            print(Env.get("{name}_MISSING"));
            print(Env.get("{name}_MISSING", "fallback"));
            """
        );

        Assert.Equal(["secret", "nil", "fallback"], result.Output);
    }

    [Fact]
    public void Args_are_the_arguments_after_the_script()
    {
        SmoltRunner runner = new();
        runner.Smolt.Arguments = ["staging", "--verbose"];

        RunResult result = runner.Run(
            """
            print(Env.args);
            print(Env.args.count());
            print(type(Env.args));
            """
        );

        Assert.Equal(["[\"staging\", \"--verbose\"]", "2", "list"], result.Output);
    }

    [Fact]
    public void Args_are_empty_without_any()
    {
        Assert.Equal(["[]"], SmoltRunner.RunOnce("print(Env.args);").Output);
    }

    [Fact]
    public void Set_sets_a_variable_and_nil_removes_it()
    {
        RunResult result = SmoltRunner.RunOnce(
            $"""
            Env.set("{name}", "on")
            print(Env.get("{name}"))
            Env.set("{name}", nil)
            print(Env.get("{name}"))
            """
        );

        Assert.Equal(["on", "nil"], result.Output);
        Assert.Null(System.Environment.GetEnvironmentVariable(name));
    }

    [Fact]
    public void Set_refuses_a_name_with_an_equals_sign()
    {
        RunResult result = SmoltRunner.RunOnce("Env.set(\"A=B\", \"x\")");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("\"A=B\" isn't a name an environment variable can have.", result.Errors);
    }

    [Fact]
    public void Stdin_reads_the_rest_of_the_input()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            print(input())
            let rest = Env.stdin()
            print(rest.length())
            print(Env.stdin() == "")
            """,
            "first\nsecond\nthird\n"
        );

        Assert.Equal(["first", "13", "true"], result.Output);
    }

    [Fact]
    public void Stdin_lines_splits_without_the_breaks()
    {
        RunResult result = SmoltRunner.RunOnce("print(Env.stdinLines())", "a,1\r\nb,2\n\nc,3\n");

        Assert.Equal(["[\"a,1\", \"b,2\", \"\", \"c,3\"]"], result.Output);
    }

    [Fact]
    public void Stdin_lines_is_empty_without_input()
    {
        Assert.Equal(["[]"], SmoltRunner.RunOnce("print(Env.stdinLines())").Output);
    }
}
