using Smolt.Runtime;
using Smolt.StandardLibrary;

namespace Smolt.Tests;

/// <summary>A host choosing <see cref="NumberMode.Double"/>: every number a script works out is an IEEE double.</summary>
public class DoubleNumberModeTests
{
    private static string[] Double(string source) => Lines(source, NumberMode.Double);

    private static string[] Exact(string source) => Lines(source, NumberMode.Exact);

    private static string[] Lines(string source, NumberMode mode)
    {
        StringWriter output = new(),
            errors = new();
        SmoltLang smolt = new(output, errors) { Numbers = mode };
        smolt.Run(source);
        Assert.Empty(smolt.Diagnostics);
        Assert.Equal("", errors.ToString());
        return output.ToString().ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
    }

    [Theory]
    [InlineData("0.1 + 0.2", "0.30000000000000004")]
    [InlineData("1 / 3", "0.3333333333333333")]
    [InlineData("0.1 + 0.2 == 0.3", "false")]
    [InlineData("10 / 2", "5")]
    [InlineData("[1, 2, 3].count / 2", "1.5")]
    [InlineData("[1, 2, 3].count / [1, 2].count", "1.5")]
    [InlineData("([1, 2].count + [1].count).isExact()", "false")]
    [InlineData("(0.5).isExact()", "false")]
    [InlineData("(2 ** 100).isExact()", "false")]
    [InlineData("(7 % 2.5).isExact()", "false")]
    [InlineData("(-0.1).isExact()", "false")]
    public void Arithmetic_is_double(string expression, string expected) =>
        Assert.Equal([expected], Double($"print({expression})"));

    [Fact]
    public void Arithmetic_in_compiled_functions_is_double() =>
        Assert.Equal(
            ["0.30000000000000004"],
            Double(
                "fun f() { let t = 0\n for (let i = 0; i < 3; i++) t = t + 0.1\n return t }\nprint(f())"
            )
        );

    [Fact]
    public void The_default_stays_exact() => Assert.Equal(["0.3"], Exact("print(0.1 + 0.2)"));

    [Fact]
    public void Callbacks_and_generators_compute_in_doubles()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter())
        {
            Numbers = NumberMode.Double,
        };
        smolt.Run("fun g() { yield 0.1 + 0.2 }\nfun cb(x) { return x / 3 }");
        Assert.Empty(smolt.Diagnostics);

        Assert.Equal(0.3333333333333333, Assert.IsType<double>(smolt.Call<object>("cb", 1)));

        Generator generator = Assert.IsType<Generator>(smolt.Call("g"));
        SmoltObject value = Assert.IsType<SmoltObject>(generator.Next());
        Assert.False(value.IsExact);
        Assert.Equal(0.30000000000000004, value.AsNumber());
    }

    [Fact]
    public void The_mode_does_not_leak_to_another_SmoltLang_on_the_same_thread()
    {
        StringWriter first = new(),
            second = new();
        SmoltLang a = new(first, new StringWriter())
        {
            RunInPlace = true,
            Numbers = NumberMode.Double,
        };
        SmoltLang b = new(second, new StringWriter()) { RunInPlace = true };

        a.Run("print(1/3)");
        b.Run("print(1/3)");

        Assert.Equal("0.3333333333333333", first.ToString().Trim());
        Assert.Equal("0.3333333333333333333333333333", second.ToString().Trim());
    }

    [Fact]
    public void One_compiled_script_runs_in_each_mode()
    {
        SmoltScript script = SmoltLang.Compile(
            "fun f() { let t = 0\n for (let i = 0; i < 3; i++) t = t + 0.1\n return t }\nprint(f(), 0.5.isExact())"
        );
        StringWriter exact = new(),
            doubles = new();
        new SmoltLang(doubles, new StringWriter()) { Numbers = NumberMode.Double }.Run(script);
        new SmoltLang(exact, new StringWriter()).Run(script);
        new SmoltLang(doubles, new StringWriter()) { Numbers = NumberMode.Double }.Run(script);

        Assert.Equal("0.3 true", exact.ToString().Trim());
        Assert.Equal(
            "0.30000000000000004 false\n0.30000000000000004 false",
            doubles.ToString().ReplaceLineEndings("\n").Trim()
        );
    }

    [Fact]
    public void The_mode_survives_a_snapshot_restore()
    {
        StringWriter output = new();
        SmoltLang smolt = new(output, new StringWriter()) { Numbers = NumberMode.Double };
        SmoltSnapshot snapshot = smolt.Snapshot();
        smolt.Restore(snapshot);

        smolt.Run("print(0.1 + 0.2)");

        Assert.Equal("0.30000000000000004", output.ToString().Trim());
    }

    [Fact]
    public async Task Changing_the_mode_while_running_is_refused()
    {
        using ManualResetEventSlim entered = new(),
            release = new();
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.SetGlobal("wait", () =>
        {
            entered.Set();
            release.Wait();
        });
        smolt.Run("fun slow() { wait() }");

        Task call = smolt.CallAsync("slow");
        entered.Wait();
        Assert.Throws<InvalidOperationException>(() => smolt.Numbers = NumberMode.Double);
        release.Set();
        await call;

        Assert.Equal(NumberMode.Exact, smolt.Numbers);
        smolt.Numbers = NumberMode.Double;
        Assert.Equal(NumberMode.Double, smolt.Numbers);
    }

    [Theory]
    [InlineData("num(\"0.1\").isExact()", "false")]
    [InlineData("Json.parse(\"[0.1]\")[0].isExact()", "false")]
    [InlineData("Csv.parse(\"a\\n0.1\", { numbers: true })[0].a.isExact()", "false")]
    public void Parsed_numbers_are_double(string expression, string expected) =>
        Assert.Equal([expected], Double($"print({expression})"));

    [Fact]
    public void Host_decimals_and_whole_numbers_arrive_as_doubles()
    {
        StringWriter output = new();
        SmoltLang smolt = new(output, new StringWriter()) { Numbers = NumberMode.Double };
        smolt.SetGlobal("rate", 0.1m);
        smolt.SetGlobal("n", 3);
        smolt.Run("print(rate + 0.2)\nprint((n).isExact())");
        Assert.Equal(
            ["0.30000000000000004", "false"],
            output.ToString().ReplaceLineEndings("\n").TrimEnd('\n').Split('\n')
        );
    }

    [Fact]
    public void Parsing_stays_exact_by_default() =>
        Assert.Equal(["true"], Exact("print(num(\"0.1\").isExact())"));

    [Fact]
    public void Negative_zero_prints_as_an_exact_mode_double_does() =>
        Assert.Equal(Exact("print(Math.double(0) * -1)"), Double("print(0 * -1)"));

    [Fact]
    public void Negative_zero_literal_prints_as_an_exact_mode_double_does() =>
        Assert.Equal(Exact("print(Math.double(0) * -1)"), Double("print(-0)"));

    public sealed class Plate
    {
        public decimal HcMean { get; } = 0.1m;

        public int N { get; } = 3;
    }

    [Fact]
    public void Host_properties_arrive_as_doubles_on_every_read()
    {
        StringWriter output = new();
        SmoltLang smolt = new(output, new StringWriter()) { Numbers = NumberMode.Double };
        smolt.SetGlobal("plate", new Plate());
        smolt.Run(
            "for (let i = 0; i < 3; i++) print(plate.hcMean.isExact(), plate.n.isExact())\n"
                + "fun mean() { return plate.hcMean }"
        );
        Assert.Empty(smolt.Diagnostics);
        Assert.Equal(
            ["false false", "false false", "false false"],
            output.ToString().ReplaceLineEndings("\n").TrimEnd('\n').Split('\n')
        );
        Assert.Equal(0.1, Assert.IsType<double>(smolt.Call<object>("mean")));
    }

    [Fact]
    public void A_decimal_argument_arrives_as_a_double()
    {
        StringWriter output = new();
        SmoltLang smolt = new(output, new StringWriter()) { Numbers = NumberMode.Double };
        smolt.Run("fun f(x) { print(x.isExact())\n return x }");
        Assert.Empty(smolt.Diagnostics);
        Assert.Equal(0.1, Assert.IsType<double>(smolt.Call<object>("f", 0.1m)));
        Assert.Equal("false", output.ToString().Trim());
    }

    [Fact]
    public async Task A_callback_the_host_calls_later_on_another_thread_computes_in_doubles()
    {
        Func<object>? callback = null;
        SmoltLang smolt = new(new StringWriter(), new StringWriter())
        {
            Numbers = NumberMode.Double,
        };
        smolt.SetGlobal("register", new Action<Func<object>>(f => callback = f));
        smolt.Run("register(() => 0.1 + 0.2)");
        Assert.Empty(smolt.Diagnostics);
        Assert.NotNull(callback);

        object result = await Task.Run(callback);
        Assert.Equal(0.30000000000000004, Assert.IsType<double>(result));
    }
}
