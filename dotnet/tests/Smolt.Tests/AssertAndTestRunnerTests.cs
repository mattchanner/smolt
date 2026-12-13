namespace Smolt.Tests;

/// <summary>assert(), and "smolt test file.smolt" running a file's test functions.</summary>
public class AssertAndTestRunnerTests
{
    [Fact]
    public void Assert_does_nothing_when_the_condition_holds()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            assert(1 + 1 == 2)
            assert("text", "a message")
            print("done")
            """
        );
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        Assert.Equal(["done"], result.Output);
    }

    [Theory]
    [InlineData("assert(false)", "Assertion failed.")]
    [InlineData("assert(nil, \"no user\")", "Assertion failed: no user")]
    [InlineData("assert(1 > 2, [1, 2])", "Assertion failed: [1, 2]")]
    public void Assert_stops_with_its_message(string source, string message)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.True(result.HasRuntimeError);
        Assert.Contains(message, result.Errors);
        Assert.Contains("[line 1]", result.Errors);
    }

    [Fact]
    public void Assert_can_be_caught()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            try { assert(false, "bad") } catch (e) { print(e) }
            """
        );
        Assert.Equal(["Assertion failed: bad"], result.Output);
    }

    private static (int Code, string Output, string Errors) Test(
        string source,
        TestOptions? options = null
    )
    {
        string folder = Path.Combine(
            Path.GetTempPath(),
            "smolt-tests",
            Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "maths.smolt");
        File.WriteAllText(path, source);
        try
        {
            StringWriter output = new(),
                errors = new();
            int code = TestRunner.Run(path, output, errors, options);
            return (code, output.ToString().Replace("\r\n", "\n"), errors.ToString());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Test_functions_run_in_order_and_a_failure_shows_its_output_and_error()
    {
        (int code, string output, _) = Test(
            """
            fun add(a, b) { return a + b }

            fun testAdds() { assert(add(1, 2) == 3) }

            fun testSubtracts() {
                print("checking")
                assert(add(1, -1) == 1, "1 + -1 should be 1")
            }

            fun testTakesArguments(x) { assert(false) }
            fun helper() { assert(false) }
            """
        );

        Assert.Equal(1, code);
        Assert.Equal(
            """
            ok      testAdds
            FAILED  testSubtracts
                    checking
                    Assertion failed: 1 + -1 should be 1
                    [line 7]

            1 passed, 1 failed

            """.Replace("\r\n", "\n"),
            output
        );
    }

    [Fact]
    public void Each_test_starts_from_fresh_globals()
    {
        (int code, string output, _) = Test(
            """
            let items = []
            fun testFirst() { items.add(1); assert(items.count() == 1) }
            fun testSecond() { items.add(2); assert(items.count() == 1) }
            """
        );

        Assert.Equal(0, code);
        Assert.EndsWith("2 passed\n", output);
    }

    [Fact]
    public void A_file_that_doesnt_compile_reports_its_errors()
    {
        (int code, _, string errors) = Test("fun testBroken( {");

        Assert.Equal(65, code);
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void A_file_without_tests_says_so()
    {
        (int code, string output, _) = Test("print(1)");

        Assert.Equal(0, code);
        Assert.StartsWith("No tests in maths.smolt", output);
    }

    private const string Maths = """
        fun add(a, b) { return a + b }
        fun testAdds() { assert(add(1, 2) == 3) }
        fun testSubtracts() {
            print("checking")
            assert(add(1, -1) == 1, "1 + -1 should be 1")
        }
        fun testMultiplies() { assert(2 * 3 == 6) }
        """;

    [Fact]
    public void Named_tests_run_alone_in_the_order_they_are_written()
    {
        (int code, string output, _) = Test(
            Maths,
            new TestOptions { Only = ["testMultiplies", "testAdds"] }
        );

        Assert.Equal(0, code);
        Assert.Equal("ok      testAdds\nok      testMultiplies\n\n2 passed\n", output);
    }

    [Fact]
    public void A_test_name_the_file_doesnt_have_is_a_usage_error()
    {
        (int code, string output, string errors) = Test(
            Maths,
            new TestOptions { Only = ["testAdds", "testDivides"] }
        );

        Assert.Equal(64, code);
        Assert.Equal("", output);
        Assert.StartsWith("maths.smolt has no test named 'testDivides'.", errors);
    }

    [Fact]
    public void Json_reports_each_test_as_a_line_of_its_own()
    {
        (int code, string output, string errors) = Test(Maths, new TestOptions { Json = true });

        Assert.Equal(1, code);
        Assert.Equal("", errors);
        List<System.Text.Json.Nodes.JsonNode> events = output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => System.Text.Json.Nodes.JsonNode.Parse(line)!)
            .ToList();
        Assert.Equal(
            ["started", "passed", "started", "failed", "started", "passed"],
            events.Select(e => e["event"]!.GetValue<string>())
        );
        Assert.Equal("testSubtracts", events[3]["test"]!.GetValue<string>());
        Assert.Equal(
            "Assertion failed: 1 + -1 should be 1",
            events[3]["message"]!.GetValue<string>()
        );
        Assert.Equal(5, events[3]["line"]!.GetValue<int>());
        Assert.Equal("checking\n", events[3]["output"]!.GetValue<string>().Replace("\r\n", "\n"));
        Assert.True(events[1]["duration"]!.GetValue<double>() >= 0);
    }

    [Fact]
    public void Json_reports_a_file_that_doesnt_compile_as_errors()
    {
        (int code, string output, _) = Test("fun testBroken( {", new TestOptions { Json = true });

        Assert.Equal(65, code);
        System.Text.Json.Nodes.JsonNode error = System.Text.Json.Nodes.JsonNode.Parse(
            output.Split('\n')[0]
        )!;
        Assert.Equal("error", error["event"]!.GetValue<string>());
        Assert.Equal(1, error["line"]!.GetValue<int>());
    }

    [Fact]
    public void Find_lists_the_tests_a_file_has()
    {
        AnalysisResult analysis = SmoltLang.Analyze(
            Maths + "\nfun testTakes(x) {}\nfun helper() {}"
        );

        Assert.Equal(
            ["testAdds", "testSubtracts", "testMultiplies"],
            TestRunner.Find(analysis).Select(f => f.Name.Lexeme)
        );
    }
}
