using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>SmoltLang.Sources: imports read through the host's reader, so drafts need no copies on disk.</summary>
public sealed class ScriptSourcesTests : IDisposable
{
    private readonly string folder = Path.Combine(
        AppContext.BaseDirectory,
        "sources-tests",
        Guid.NewGuid().ToString("N")
    );

    public ScriptSourcesTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string Write(string name, string source)
    {
        string path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, source);
        return path;
    }

    private SmoltLang Smolt(StringWriter output, Func<string, string?>? sources = null) =>
        new(output, output)
        {
            BaseDirectory = folder,
            Locator = new ModuleLocator(null, []),
            Sources = sources,
        };

    private string Run(Func<string, string?>? sources, string source)
    {
        StringWriter output = new();
        SmoltLang smolt = Smolt(output, sources);
        smolt.Run(source);
        return output.ToString().ReplaceLineEndings("\n").TrimEnd();
    }

    [Fact]
    public void An_import_reads_a_draft_instead_of_the_file()
    {
        string path = Write("rates.smolt", "let rate = 5");
        var sources = ScriptSources.Overlay([new(path, "let rate = 7")]);

        Assert.Equal("7", Run(sources, """import "rates.smolt" as r; print(r.rate)"""));
        Assert.Equal("5", Run(null, """import "rates.smolt" as r; print(r.rate)"""));
    }

    [Fact]
    public void A_draft_not_on_disk_is_found_by_a_bare_name_and_a_path()
    {
        var sources = ScriptSources.Overlay([
            new(Path.Combine(folder, "fresh.smolt"), "let name = \"fresh\""),
            new(Path.Combine(folder, "lib", "deep.smolt"), "let name = \"deep\""),
        ]);

        Assert.Equal(
            "fresh\ndeep",
            Run(
                sources,
                """
                import "fresh" as a;
                import "lib/deep.smolt" as b;
                print(a.name);
                print(b.name);
                """
            )
        );
    }

    [Fact]
    public void Files_that_are_not_drafts_are_read_from_disk_and_see_the_drafts()
    {
        Write(
            "pricing.smolt",
            """
            import "loyalty.smolt" as loyalty;
            fun price(total) { return total - loyalty.discount(total); }
            """
        );
        string loyalty = Write("loyalty.smolt", "fun discount(total) { return 1; }");
        var sources = ScriptSources.Overlay([
            new(loyalty, "fun discount(total) { return total / 10; }"),
        ]);

        Assert.Equal("90", Run(sources, """import "pricing.smolt" as p; print(p.price(100))"""));
        Assert.Equal("99", Run(null, """import "pricing.smolt" as p; print(p.price(100))"""));
    }

    [Fact]
    public void A_file_the_reader_does_not_have_is_not_found()
    {
        Write("rates.smolt", "let rate = 5");
        StringWriter output = new();
        SmoltLang smolt = Smolt(output, _ => null);

        smolt.Run("""import "rates" as r;""");

        Assert.True(smolt.HasRuntimeError);
        Assert.StartsWith("Can't find the module 'rates'.", smolt.Diagnostics.Last().Message);

        smolt.Run("""import "lib/rates.smolt" as r;""");

        Assert.Equal(
            "Can't read 'lib/rates.smolt': there's no such file.",
            smolt.Diagnostics.Last().Message
        );
    }

    [Fact]
    public void A_draft_and_the_file_at_the_same_path_each_keep_their_compiled_script()
    {
        string path = Write("shared.smolt", "let version = \"disk\"");
        var sources = ScriptSources.Overlay([new(path, "let version = \"draft\"")]);

        for (int i = 0; i < 3; i++)
        {
            Assert.Equal("draft", Run(sources, """import "shared.smolt" as s; print(s.version)"""));
            Assert.Equal("disk", Run(null, """import "shared.smolt" as s; print(s.version)"""));
        }

        Assert.Equal(
            ["let version = \"disk\"", "let version = \"draft\""],
            SmoltScript.KeptTexts(path)
        );
    }

    [Fact]
    public async Task Drafts_and_the_file_run_at_the_same_time_without_mixing()
    {
        string path = Write("busy.smolt", "let version = \"disk\"");
        var drafts = Enumerable
            .Range(0, 8)
            .Select(i => ScriptSources.Overlay([new(path, $"let version = \"draft {i % 3}\"")]))
            .Prepend(null)
            .ToList();

        string[] results = await Task.WhenAll(
            Enumerable
                .Range(0, 200)
                .Select(i =>
                    Task.Run(async () =>
                    {
                        StringWriter output = new();
                        SmoltLang smolt = Smolt(output, drafts[i % drafts.Count]);
                        await smolt.RunAsync("""import "busy.smolt" as s; print(s.version)""");
                        return output.ToString().Trim();
                    })
                )
        );

        for (int i = 0; i < results.Length; i++)
            Assert.Equal(
                i % drafts.Count == 0 ? "disk" : $"draft {(i % drafts.Count - 1) % 3}",
                results[i]
            );
    }

    [Fact]
    public void Only_a_few_texts_of_a_path_are_kept()
    {
        string path = Write("many.smolt", "let n = 0");
        for (int i = 1; i <= 6; i++)
            Run(
                ScriptSources.Overlay([new(path, $"let n = {i}")]),
                """import "many.smolt" as m;"""
            );

        Assert.Equal(SmoltScript.TextsKept, SmoltScript.KeptTexts(path).Count());
        Assert.Equal("let n = 6", SmoltScript.KeptTexts(path).First());
    }

    [Fact]
    public async Task Tests_run_against_the_drafts()
    {
        string path = Write("loyalty.smolt", "fun discount(total) { return 1; }");
        const string Pricing = """
            import "loyalty.smolt" as loyalty;
            fun testDiscount() { assert(loyalty.discount(100) == 10, "draft not seen"); }
            """;

        TestResults onDisk = await TestRunner.RunAsync(Pricing, folder);
        TestResults withDraft = await TestRunner.RunAsync(
            Pricing,
            folder,
            new TestOptions
            {
                Sources = ScriptSources.Overlay([
                    new(path, "fun discount(total) { return total / 10; }"),
                ]),
            }
        );

        Assert.False(onDisk.Passed);
        Assert.True(withDraft.Passed, withDraft.Tests.Single().Error?.Message);
    }

    [Fact]
    public void Tooling_for_the_host_reads_imports_through_the_same_reader()
    {
        string path = Write("rates.smolt", "let rate = 5");
        string script = Path.Combine(folder, "main.smolt");
        SmoltLang smolt = Smolt(
            new StringWriter(),
            ScriptSources.Overlay([new(path, "let rate = 5\nlet extra = 1")])
        );

        LanguageService tooling = smolt.LanguageServiceFor(
            """import "rates.smolt" as r; print(r.extra)""",
            script
        );

        Assert.Empty(tooling.GetImportDiagnostics());
        Assert.Empty(tooling.GetNameDiagnostics());
        Assert.Contains("extra", tooling.GetCompletions(1, 36).Items.Select(i => i.Label));
    }

    [Fact]
    public void Overlay_compares_full_paths_ignoring_case()
    {
        var sources = ScriptSources.Overlay([new(Path.Combine(folder, "A.smolt"), "draft")], _ =>
            "under"
        );

        Assert.Equal("draft", sources(Path.Combine(folder, "sub", "..", "a.SMOLT")));
        Assert.Equal("under", sources(Path.Combine(folder, "b.smolt")));
    }
}
