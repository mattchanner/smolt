namespace Smolt.Tests;

/// <summary>The command line: a usage message rather than a crash when no script can be run.</summary>
public class CliTests
{
    private static (int Code, string Output, string Errors) RunCli(params string[] args)
    {
        TextWriter output = Console.Out, errors = Console.Error;
        StringWriter capturedOutput = new(), capturedErrors = new();
        Console.SetOut(capturedOutput);
        Console.SetError(capturedErrors);
        try
        {
            return (Program.Main(args), capturedOutput.ToString(), capturedErrors.ToString());
        }
        finally
        {
            Console.SetOut(output);
            Console.SetError(errors);
        }
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    public void Help_prints_the_usage(string flag)
    {
        (int code, string output, _) = RunCli(flag);

        Assert.Equal(0, code);
        Assert.Contains("smolt script.smolt [args]", output);
    }

    [Fact]
    public void A_script_that_doesnt_exist_is_reported_with_the_usage()
    {
        (int code, _, string errors) = RunCli("no-such-script.smolt");

        Assert.Equal(Program.UsageError, code);
        Assert.StartsWith("Can't find the script 'no-such-script.smolt'.", errors);
        Assert.Contains("Usage:", errors);
    }

    [Fact]
    public void Test_names_the_script_whose_tests_it_runs()
    {
        (int code, _, string errors) = RunCli("test", "no-such-script.smolt");

        Assert.Equal(Program.UsageError, code);
        Assert.StartsWith("Can't find the script 'no-such-script.smolt'.", errors);
    }
}
