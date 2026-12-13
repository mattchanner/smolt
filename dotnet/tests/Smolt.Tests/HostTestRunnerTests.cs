namespace Smolt.Tests;

/// <summary>A host running a script's tests from its source, set up as it sets up a real run.</summary>
public class HostTestRunnerTests
{
    public sealed class Order(decimal total)
    {
        public decimal Total { get; } = total;
    }

    public sealed class ShopModule(params string[] codes)
    {
        public bool IsPromotion(string code) => codes.Contains(code);
    }

    private const string Rules = """
        fun discount(order: Order) {
            return order.total > 100 ? 10 : 0
        }

        fun testLargeOrders() { assert(discount(Order(120)) == 10) }
        fun testSmallOrders() { assert(discount(Order(20)) == 0) }
        fun testPromotion() { assert(Shop.isPromotion("SPRING")) }
        """;

    private static readonly TestOptions Shop = new()
    {
        Prepare = smolt =>
        {
            smolt.AddType<Order>();
            smolt.AddModule(new ShopModule("SPRING"), "Shop");
        },
    };

    [Fact]
    public async Task Prepare_gives_each_test_the_hosts_types_and_modules()
    {
        TestResults results = await TestRunner.RunAsync(Rules, options: Shop);

        Assert.True(results.Passed, string.Join("\n", results.Tests.Select(t => t.Error?.Message)));
        Assert.Equal(
            ["testLargeOrders", "testSmallOrders", "testPromotion"],
            results.Tests.Select(t => t.Name)
        );
    }

    [Fact]
    public async Task Without_the_hosts_setup_the_tests_fail()
    {
        TestResults results = await TestRunner.RunAsync(Rules);

        Assert.False(results.Passed);
        Assert.All(results.Tests, t => Assert.False(t.Passed));
    }

    [Fact]
    public async Task Each_test_gives_its_name_error_and_output()
    {
        TestResults results = await TestRunner.RunAsync(
            """
            print("loading")
            fun testAdds() { assert(1 + 1 == 2) }
            fun testSubtracts() {
                print("checking")
                assert(1 - 1 == 1, "1 - 1 should be 1")
            }
            """
        );

        Assert.False(results.Passed);
        Assert.Empty(results.Diagnostics);
        TestOutcome adds = results.Tests[0],
            subtracts = results.Tests[1];
        Assert.True(adds.Passed);
        Assert.Null(adds.Error);
        Assert.Equal("loading\n", adds.Output.Replace("\r\n", "\n"));
        Assert.Equal("testSubtracts", subtracts.Name);
        Assert.False(subtracts.Passed);
        Assert.Equal("Assertion failed: 1 - 1 should be 1", subtracts.Error!.Message);
        Assert.Equal(5, subtracts.Error.Line);
        Assert.True(subtracts.Error.Column > 0);
        Assert.Null(subtracts.Error.File);
        Assert.Equal("loading\nchecking\n", subtracts.Output.Replace("\r\n", "\n"));
        Assert.True(subtracts.Duration >= TimeSpan.Zero);
    }

    [Fact]
    public async Task A_script_that_doesnt_compile_runs_no_tests()
    {
        TestResults results = await TestRunner.RunAsync("fun testBroken( {");

        Assert.False(results.Passed);
        Assert.Empty(results.Tests);
        Assert.Contains(results.Diagnostics, d => !d.IsWarning && d.Line == 1);
    }

    [Fact]
    public async Task Only_the_named_tests_run_and_an_unknown_name_is_refused()
    {
        TestResults results = await TestRunner.RunAsync(
            Rules,
            options: Shop with
            {
                Only = ["testPromotion"],
            }
        );
        Assert.Equal(["testPromotion"], results.Tests.Select(t => t.Name));

        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() =>
            TestRunner.RunAsync(Rules, options: Shop with { Only = ["testMissing"] })
        );
        Assert.StartsWith("The script has no test named 'testMissing'.", error.Message);
    }

    [Fact]
    public async Task Imports_are_found_relative_to_the_base_directory()
    {
        string folder = Path.Combine(
            Path.GetTempPath(),
            "smolt-tests",
            Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(Path.Combine(folder, "lib"));
        File.WriteAllText(
            Path.Combine(folder, "lib", "tax.smolt"),
            """
            fun withTax(amount) { return amount * 1.2 }
            fun broken() {
                return nothing
            }
            """
        );
        try
        {
            TestResults results = await TestRunner.RunAsync(
                """
                import "lib/tax.smolt" as tax
                fun testTax() { assert(tax.withTax(10) == 12) }
                fun testBroken() { tax.broken() }
                """,
                folder
            );

            Assert.True(results.Tests[0].Passed, results.Tests[0].Error?.Message);
            Diagnostic error = results.Tests[1].Error!;
            Assert.Equal(Path.Combine(folder, "lib", "tax.smolt"), error.File);
            Assert.Equal(3, error.Line);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_limit_set_in_prepare_stops_a_test_that_never_ends()
    {
        TestOptions limited = new() { Prepare = smolt => smolt.MaxSteps = 1_000 };

        TestResults results = await TestRunner.RunAsync(
            """
            fun testForever() { while (true) {} }
            fun testFinishes() { assert(true) }
            """,
            options: limited
        );

        Assert.False(results.Tests[0].Passed);
        Assert.Equal("The script took more than 1,000 steps.", results.Tests[0].Error!.Message);
        Assert.True(results.Tests[1].Passed);
    }

    [Fact]
    public async Task A_timeout_set_in_prepare_stops_a_test_that_never_ends()
    {
        TestOptions limited = new()
        {
            Prepare = smolt => smolt.Timeout = TimeSpan.FromMilliseconds(200),
        };

        TestResults results = await TestRunner.RunAsync(
            "fun testForever() { while (true) {} }",
            options: limited
        );

        Assert.StartsWith("The script took longer than", results.Tests[0].Error!.Message);
    }

    [Fact]
    public async Task Limits_count_each_test_on_its_own()
    {
        // Each test takes about 600 steps: under the limit alone, over it together.
        TestOptions limited = new() { Prepare = smolt => smolt.MaxSteps = 1_000 };

        TestResults results = await TestRunner.RunAsync(
            """
            fun count() { let n = 0; for (let i in range(600)) { n++ } return n }
            fun testOne() { assert(count() == 600) }
            fun testTwo() { assert(count() == 600) }
            """,
            options: limited
        );

        Assert.True(results.Passed, results.Tests.FirstOrDefault(t => !t.Passed)?.Error?.Message);
    }

    [Fact]
    public void Smolt_test_uses_prepare_too_and_reports_as_before()
    {
        string folder = Path.Combine(
            Path.GetTempPath(),
            "smolt-tests",
            Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "rules.smolt");
        File.WriteAllText(
            path,
            Rules + "\nfun testFails() {\n    print(\"checking\")\n    assert(false, \"no\")\n}\n"
        );
        try
        {
            StringWriter output = new(),
                errors = new();
            int code = TestRunner.Run(path, output, errors, Shop);

            Assert.Equal(1, code);
            Assert.Equal(
                """
                ok      testLargeOrders
                ok      testSmallOrders
                ok      testPromotion
                FAILED  testFails
                        checking
                        Assertion failed: no
                        [line 10]

                3 passed, 1 failed

                """.Replace("\r\n", "\n"),
                output.ToString().Replace("\r\n", "\n")
            );
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
