namespace Smolt.Tests;

/// <summary>The command line: a usage message rather than a crash when no script can be run.</summary>
public class CliTests
{
    private static (int Code, string Output, string Errors) RunCli(params string[] args)
    {
        TextWriter output = Console.Out,
            errors = Console.Error;
        StringWriter capturedOutput = new(),
            capturedErrors = new();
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

    [Theory]
    [InlineData("--version")]
    [InlineData("-v")]
    public void Version_prints_the_version_without_a_commit(string flag)
    {
        (int code, string output, string errors) = RunCli(flag);

        Assert.Equal(0, code);
        Assert.Equal("", errors);
        Assert.Matches(@"^smolt \d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?\r?\n$", output);
        Assert.Equal(
            $"smolt {typeof(Program).Assembly.GetName().Version!.ToString(3)}",
            output.TrimEnd().Split('-')[0]
        );
    }

    [Fact]
    public void The_usage_mentions_the_version_flag()
    {
        Assert.Contains("smolt --version", Program.Usage);
    }

    [Fact]
    public void A_script_that_doesnt_exist_is_reported_with_the_usage()
    {
        (int code, _, string errors) = RunCli("no-such-script.smolt");

        Assert.Equal(Program.UsageError, code);
        Assert.StartsWith("Can't find the script 'no-such-script.smolt'.", errors);
        Assert.Contains("Usage:", errors);
    }

    private static string TempFolder()
    {
        string folder = Path.Combine(
            Path.GetTempPath(),
            "smolt-fmt-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(folder);
        return folder;
    }

    [Fact]
    public void Fmt_formats_the_scripts_in_a_folder_and_below_in_place()
    {
        string folder = TempFolder();
        try
        {
            File.WriteAllText(Path.Combine(folder, "a.smolt"), "let x=1");
            File.WriteAllText(Path.Combine(folder, "tidy.smolt"), "let y = 2\n");
            Directory.CreateDirectory(Path.Combine(folder, "lib"));
            File.WriteAllText(Path.Combine(folder, "lib", "b.smolt"), "fun f(){\nreturn 1}");
            Directory.CreateDirectory(Path.Combine(folder, "bin"));
            File.WriteAllText(Path.Combine(folder, "bin", "c.smolt"), "let z=3");

            (int code, string output, _) = RunCli("fmt", folder);

            Assert.Equal(0, code);
            Assert.Equal("let x = 1\n", File.ReadAllText(Path.Combine(folder, "a.smolt")));
            Assert.Equal(
                "fun f() {\n    return 1 }\n",
                File.ReadAllText(Path.Combine(folder, "lib", "b.smolt"))
            );
            Assert.Equal("let z=3", File.ReadAllText(Path.Combine(folder, "bin", "c.smolt")));
            Assert.Contains("a.smolt: formatted", output);
            Assert.DoesNotContain("tidy.smolt", output);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Fmt_check_lists_scripts_not_formatted_and_changes_nothing()
    {
        string folder = TempFolder();
        try
        {
            string messy = Path.Combine(folder, "messy.smolt");
            File.WriteAllText(messy, "let x=1");
            File.WriteAllText(Path.Combine(folder, "tidy.smolt"), "let y = 2\n");

            (int code, string output, _) = RunCli("fmt", "--check", folder);

            Assert.Equal(FormatCommand.NotFormatted, code);
            Assert.Equal($"{messy}: not formatted", output.Trim());
            Assert.Equal("let x=1", File.ReadAllText(messy));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Fmt_leaves_a_script_with_syntax_errors_and_says_so()
    {
        string folder = TempFolder();
        try
        {
            string broken = Path.Combine(folder, "broken.smolt");
            File.WriteAllText(broken, "fun f( {");

            (int code, _, string errors) = RunCli("fmt", broken);

            Assert.Equal(FormatCommand.SyntaxErrors, code);
            Assert.Contains("broken.smolt: has syntax errors", errors);
            Assert.Equal("fun f( {", File.ReadAllText(broken));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Fmt_keeps_a_byte_order_mark()
    {
        string folder = TempFolder();
        try
        {
            string script = Path.Combine(folder, "bom.smolt");
            File.WriteAllText(script, "let x=1", new System.Text.UTF8Encoding(true));

            RunCli("fmt", script);

            Assert.Equal(
                [0xEF, 0xBB, 0xBF, .. "let x = 1\n"u8.ToArray()],
                File.ReadAllBytes(script)
            );
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Test_names_the_script_whose_tests_it_runs()
    {
        (int code, _, string errors) = RunCli("test", "no-such-script.smolt");

        Assert.Equal(Program.UsageError, code);
        Assert.StartsWith("Can't find the script 'no-such-script.smolt'.", errors);
    }

    [Fact]
    public void Test_takes_json_and_the_names_of_tests_to_run()
    {
        string folder = TempFolder();
        try
        {
            string script = Path.Combine(folder, "maths.smolt");
            File.WriteAllText(script, "fun testOne() {}\nfun testTwo() { assert(false) }\n");

            (int code, string output, _) = RunCli("test", "--json", script, "testOne");

            Assert.Equal(0, code);
            Assert.Equal(2, output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
            Assert.Contains("\"testOne\"", output);
            Assert.DoesNotContain("testTwo", output);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Scripts_and_tests_run_from_the_command_line_may_send_any_request()
    {
        using WebServer server = WebServer.Start(app =>
            Microsoft.AspNetCore.Builder.EndpointRouteBuilderExtensions.Map(
                app,
                "/echo",
                (Microsoft.AspNetCore.Http.HttpContext context) => context.Request.Method
            )
        );
        string folder = TempFolder();
        try
        {
            string script = Path.Combine(folder, "web.smolt");
            File.WriteAllText(
                script,
                $$"""
                fun sent() {
                    let options = { headers: { "X-Custom": "1" } }
                    return Http.delete("{{server.Url}}/echo", options).text
                }
                fun testSends() {
                    assert(sent() == "DELETE")
                }
                assert(sent() == "DELETE")
                """
            );

            (int runCode, _, string runErrors) = RunCli(script);
            (int testCode, string testOutput, _) = RunCli("test", script);

            Assert.True(runCode == 0, runErrors);
            Assert.True(testCode == 0, testOutput);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void A_runtime_error_is_followed_by_the_script_stack_trace()
    {
        string folder = TempFolder();
        try
        {
            string script = Path.Combine(folder, "app.smolt");
            File.WriteAllText(
                script,
                "fun half(n) {\n  return n / missing\n}\nfun main() {\n  return half(4)\n}\nmain()\n"
            );

            (int code, _, string errors) = RunCli(script);

            Assert.Equal(70, code);
            Assert.Equal(
                """
                Undefined variable 'missing'.
                [line 2]
                  in half (line 2)
                  in main (line 5)
                  in script (line 7)

                """.ReplaceLineEndings("\n"),
                errors.Replace("\r\n", "\n")
            );
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void An_error_at_the_top_level_has_no_stack_trace()
    {
        Diagnostic error = new(DiagnosticKind.Runtime, 2, 1, 1, "No.")
        {
            StackTrace = [new ScriptStackFrame("script", null, 2, 1)],
        };

        Assert.Empty(Program.StackTraceLines(error));
    }

    [Fact]
    public void Deep_recursion_prints_each_run_of_the_same_frame_once()
    {
        ScriptStackFrame f = new("f", null, 2, 10),
            script = new("script", null, 4, 1);
        Diagnostic error = new(DiagnosticKind.Runtime, 2, 10, 1, "Stack overflow.")
        {
            StackTrace = [.. Enumerable.Repeat(f, 49), script],
            OmittedFrames = 9_951,
        };

        Assert.Equal(
            [
                "  in f (line 2)",
                "  ... 39 more times",
                "  ... 9,951 more calls",
                "  in f (line 2)",
                "  ... 8 more times",
                "  in script (line 4)",
            ],
            Program.StackTraceLines(error)
        );
    }
}
