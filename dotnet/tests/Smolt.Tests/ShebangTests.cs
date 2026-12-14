using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>A "#!" first line, so a script marked executable runs on its own.</summary>
public class ShebangTests
{
    private const string Script = "#!/usr/bin/env smolt\nprint(\"hi\")\n";

    [Fact]
    public void A_first_line_starting_hash_bang_is_skipped()
    {
        RunResult result = SmoltRunner.RunOnce(Script);

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["hi"], result.Output);
    }

    [Fact]
    public void It_works_with_windows_line_endings()
    {
        RunResult result = SmoltRunner.RunOnce(Script.Replace("\n", "\r\n"));

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["hi"], result.Output);
    }

    [Fact]
    public void Hash_bang_anywhere_else_is_still_an_error()
    {
        Assert.True(SmoltRunner.RunOnce("print(1)\n#!/usr/bin/env smolt\n").HasError);
        Assert.True(SmoltRunner.RunOnce(" #!/usr/bin/env smolt\n").HasError);
    }

    [Fact]
    public void The_formatter_keeps_it()
    {
        Assert.Equal(Script, Formatter.Format(Script));
        Assert.Equal(Script, Formatter.Format("#!/usr/bin/env smolt\nprint( \"hi\" )\n"));
    }

    [Fact]
    public void It_documents_nothing_and_the_editor_finds_nothing()
    {
        LanguageService service = LanguageService.Create(
            "#!/usr/bin/env smolt\nfun greet() { }\ngreet()\n"
        );

        Assert.Empty(service.Analysis.Diagnostics.Concat(service.GetNameDiagnostics()));
        Assert.DoesNotContain("smolt", service.GetHover(3, 2)?.Documentation ?? "");
    }
}
