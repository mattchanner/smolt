namespace Smolt.Tests;

/// <summary>Env.exit: ending a script with an exit code.</summary>
public class ExitTests
{
    [Fact]
    public void Exit_ends_the_run_with_its_code_and_reports_nothing()
    {
        SmoltRunner runner = new();
        RunResult result = runner.Run("print(1)\nEnv.exit(3)\nprint(2)");

        Assert.Equal(["1"], result.Output);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        Assert.Equal("", result.Errors);
        Assert.Equal(3, runner.Smolt.ExitCode);
    }

    [Fact]
    public void The_code_is_zero_by_default_and_null_without_an_exit()
    {
        SmoltRunner runner = new();
        runner.Run("Env.exit()");
        Assert.Equal(0, runner.Smolt.ExitCode);

        runner.Run("print(1)");
        Assert.Null(runner.Smolt.ExitCode);
    }

    [Fact]
    public void Catch_and_finally_dont_stop_it()
    {
        SmoltRunner runner = new();
        RunResult result = runner.Run(
            """
            fun leave() {
                try {
                    Env.exit(2)
                } catch (e) {
                    print("caught")
                } finally {
                    print("finally")
                }
            }
            leave()
            print("after")
            """
        );

        Assert.Empty(result.Output);
        Assert.Equal(2, runner.Smolt.ExitCode);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("256")]
    public void A_code_out_of_range_is_an_error(string code)
    {
        SmoltRunner runner = new();
        RunResult result = runner.Run($"Env.exit({code})");

        Assert.True(result.HasRuntimeError);
        Assert.Contains($"An exit code is from 0 to 255, not {code}.", result.Errors);
        Assert.Null(runner.Smolt.ExitCode);
    }

    [Fact]
    public void A_host_call_that_exits_fails_saying_so()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.Run("fun stop() { Env.exit(5) }");

        ScriptException error = Assert.Throws<ScriptException>(() => smolt.Call("stop"));
        Assert.StartsWith("The script exited with code 5.", error.Message);
    }

    [Fact]
    public void The_command_line_returns_the_code()
    {
        string folder = Directory.CreateTempSubdirectory("smolt-exit-").FullName;
        try
        {
            string path = Path.Combine(folder, "exits.smolt");
            File.WriteAllText(path, "Env.exit(7)\n");
            Assert.Equal(7, Program.Main([path]));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Exit_ends_a_repl_session()
    {
        StringWriter output = new();
        SmoltLang smolt = new(output, output);

        Repl.Run(smolt, new StringReader("print(1)\nEnv.exit(9)\nprint(2)\n"), output);

        Assert.Equal("> 1\n> ", output.ToString().Replace("\r\n", "\n"));
        Assert.Equal(9, smolt.ExitCode);
    }
}
