using System.Diagnostics;

namespace Smolt.Tests;

/// <summary>The Shell module: running programs and command lines.</summary>
public sealed class ShellTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("smolt-shell-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    private static bool Windows => OperatingSystem.IsWindows();

    private RunResult Run(string source)
    {
        SmoltRunner runner = new();
        runner.Smolt.BaseDirectory = folder;
        return runner.Run(source);
    }

    private static string Quoted(string text) =>
        "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("$", "\\$") + "\"";

    [Fact]
    public void Sh_runs_a_command_line_and_keeps_its_output()
    {
        RunResult result = Run(
            """
            let result = Shell.sh("echo hello")
            print(result.ok, result.code)
            print(result.lines())
            print(result.output.trim())
            """
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["true 0", "[\"hello\"]", "hello"], result.Output);
    }

    [Fact]
    public void A_failing_program_is_not_an_error()
    {
        RunResult result = Run(
            """
            let result = Shell.sh("exit 3")
            print(result.ok, result.code)
            """
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["false 3"], result.Output);
    }

    [Fact]
    public void Errors_are_kept_apart_from_output()
    {
        RunResult result = Run(
            """
            let result = Shell.sh("echo oops 1>&2")
            print(result.output == "", result.errors.trim())
            """
        );

        Assert.Equal(["true oops"], result.Output);
    }

    [Fact]
    public void Run_starts_a_program_with_its_arguments_unquoted()
    {
        // The argument has a space and a quote, which would need quoting on a command line.
        string program = Windows ? "cmd.exe" : "/bin/sh";
        string args = Windows
            ? "[\"/d\", \"/c\", \"echo %SMOLT_ARG%\"]"
            : "[\"-c\", \"printf '%s|' \\\"$@\\\"\", \"sh\", \"a b\", \"it's\"]";
        RunResult result = Run(
            $$"""
            let result = Shell.run({{Quoted(program)}}, {{args}}, { env: { SMOLT_ARG: "a b" } })
            print(result.output.trim())
            """
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal([Windows ? "a b" : "a b|it's|"], result.Output);
    }

    [Fact]
    public void Input_is_written_to_the_program()
    {
        RunResult result = Run(
            """
            print(Shell.sh("sort", { input: "pear\napple\n" }).lines())
            """
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["[\"apple\", \"pear\"]"], result.Output);
    }

    [Fact]
    public void Env_adds_variables_for_the_program_only()
    {
        string read = Windows ? "echo %SMOLT_SHELL_TEST%" : "echo $SMOLT_SHELL_TEST";
        RunResult result = Run(
            $$"""
            print(Shell.sh({{Quoted(read)}}, { env: { SMOLT_SHELL_TEST: "set" } }).output.trim())
            print(Env.get("SMOLT_SHELL_TEST"))
            """
        );

        Assert.Equal(["set", "nil"], result.Output);
    }

    [Fact]
    public void Cwd_is_relative_to_the_script()
    {
        // A file only the folder has, since a temporary folder's path can differ by a link (macOS).
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        File.WriteAllText(Path.Combine(folder, "sub", "marker.txt"), "");
        RunResult result = Run(
            $$"""
            print(Shell.sh({{Quoted(Windows ? "dir /b" : "ls")}}, { cwd: "sub" }).lines())
            """
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["[\"marker.txt\"]"], result.Output);
    }

    [Fact]
    public void A_missing_folder_is_an_error()
    {
        RunResult result = Run("Shell.sh(\"echo hi\", { cwd: \"missing\" })");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("There's no folder", result.Errors);
    }

    [Fact]
    public void Echo_prints_the_output_as_it_comes_and_keeps_it()
    {
        RunResult result = Run(
            """
            let result = Shell.sh("echo one&& echo two", { echo: true })
            print(result.lines().count())
            """
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["one", "two", "2"], result.Output.Select(line => line.Trim()));
    }

    [Fact]
    public void A_timeout_ends_the_program_and_is_an_error()
    {
        string slow = Windows ? "ping -n 6 127.0.0.1 > nul" : "sleep 5";
        Stopwatch stopwatch = Stopwatch.StartNew();

        RunResult result = Run($"Shell.sh({Quoted(slow)}, {{ timeout: 0.5 }})");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("The shell took longer than 0.5 seconds.", result.Errors);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(4), stopwatch.Elapsed.ToString());
    }

    [Fact]
    public void Stopping_the_script_ends_the_program()
    {
        string slow = Windows ? "ping -n 6 127.0.0.1 > nul" : "sleep 5";
        SmoltRunner runner = new();
        runner.Smolt.Timeout = TimeSpan.FromMilliseconds(500);
        Stopwatch stopwatch = Stopwatch.StartNew();

        RunResult result = runner.Run($"Shell.sh({Quoted(slow)})");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("The script took longer than", result.Errors);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(4), stopwatch.Elapsed.ToString());
    }

    [Fact]
    public void A_program_that_cant_start_is_an_error_naming_it()
    {
        RunResult result = Run("Shell.run(\"no-such-program-for-smolt\")");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Can't run \"no-such-program-for-smolt\"", result.Errors);
    }

    [Fact]
    public void An_unknown_option_is_an_error_listing_them()
    {
        RunResult result = Run("Shell.sh(\"echo\", { dir: \".\" })");

        Assert.True(result.HasRuntimeError);
        Assert.Contains(
            "Shell has no option \"dir\". The options are cwd, input, env, timeout, echo.",
            result.Errors
        );
    }
}
