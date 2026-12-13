namespace Smolt.Tests;

/// <summary>The REPL shows the value of an expression typed on its own.</summary>
public sealed class ShowExpressionValuesTests : IDisposable
{
    private readonly string folder = Path.Combine(
        Path.GetTempPath(),
        $"smolt-repl-{Guid.NewGuid():N}"
    );

    public ShowExpressionValuesTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static SmoltRunner Repl()
    {
        SmoltRunner runner = new();
        runner.Smolt.ShowExpressionValues = true;
        return runner;
    }

    [Fact]
    public void An_expression_on_its_own_shows_its_value()
    {
        SmoltRunner repl = Repl();
        repl.Run("let names = [\"ada\", \"grace\"]");

        Assert.Equal(["2"], repl.Run("names.count()").Output);
        Assert.Equal(["\"hi ada\""], repl.Run("\"hi \" + names[0]").Output);
        Assert.Equal(["[\"ada\", \"grace\"]"], repl.Run("names").Output);
        Assert.Equal(["3", "true"], repl.Run("1 + 2\nnames.contains(\"ada\")").Output);
    }

    [Fact]
    public void Declarations_print_and_nil_show_nothing_extra()
    {
        SmoltRunner repl = Repl();

        Assert.Empty(repl.Run("let x = 1").Output);
        Assert.Equal(["printed"], repl.Run("print(\"printed\")").Output);
        Assert.Empty(repl.Run("fun nothing() { }\nnothing()").Output);
        Assert.Empty(repl.Run("nil").Output);
        Assert.Equal(["5"], repl.Run("x = 5").Output);
    }

    [Fact]
    public void Only_top_level_expressions_show_their_values()
    {
        SmoltRunner repl = Repl();

        RunResult result = repl.Run("fun f() { 1 + 1\n  return 3 }\nif (true) { 4 }\nf()");

        Assert.Equal(["3"], result.Output);
    }

    [Fact]
    public void An_imported_file_does_not_show_its_values()
    {
        File.WriteAllText(
            Path.Combine(folder, "lib.smolt"),
            "1 + 1\nfun twice(n) { return n * 2 }"
        );
        SmoltRunner repl = Repl();
        repl.Smolt.BaseDirectory = folder;

        RunResult result = repl.Run("import \"lib.smolt\" as lib\nlib.twice(21)");

        Assert.Equal(["42"], result.Output);
    }

    [Fact]
    public void Scripts_show_nothing_unless_asked()
    {
        Assert.Empty(SmoltRunner.RunOnce("1 + 2").Output);
    }
}
