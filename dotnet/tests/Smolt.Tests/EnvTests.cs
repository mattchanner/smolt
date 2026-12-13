namespace Smolt.Tests;

/// <summary>Env.get and Env.args.</summary>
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
}
