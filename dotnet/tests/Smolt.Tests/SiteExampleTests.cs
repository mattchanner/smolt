using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>The examples on the website's home page (site/examples) run, and the editor finds nothing in them.</summary>
public class SiteExampleTests
{
    private static string FindFolder()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string folder = Path.Combine(dir.FullName, "site", "examples");
            if (Directory.Exists(folder))
                return folder;
        }

        throw new DirectoryNotFoundException("site/examples");
    }

    public static TheoryData<string> Examples() =>
        new(Directory.GetFiles(FindFolder(), "*.smolt").Select(Path.GetFileName).Order()!);

    [Theory]
    [MemberData(nameof(Examples))]
    public void Has_no_problems_in_the_editor(string name)
    {
        string path = Path.Combine(FindFolder(), name);
        LanguageService service = LanguageService.Create(File.ReadAllText(path), path);

        Assert.Empty(
            service.Analysis.Diagnostics.Concat(service.GetNameDiagnostics()).Select(d => d.Message)
        );
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void Runs_without_errors(string name)
    {
        if (name.Contains("web"))
            return; // It calls GitHub's API.

        // The files example writes settings.json beside itself, so it runs in a folder of its own.
        string folder = Directory.CreateTempSubdirectory("smolt-site-").FullName;
        try
        {
            SmoltRunner runner = new();
            runner.Smolt.BaseDirectory = folder;
            runner.Smolt.Imports = ImportPolicy.DotNet; // as the smolt command allows
            RunResult result = runner.Run(File.ReadAllText(Path.Combine(FindFolder(), name)));

            Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void Fits_a_phone_screen_without_scrolling(string name)
    {
        // site.css sizes the code so that 44 columns fit a 390-pixel-wide phone.
        string[] tooLong = File.ReadAllLines(Path.Combine(FindFolder(), name))
            .Where(line => line.Length > 44)
            .ToArray();
        Assert.Empty(tooLong);
    }

    [Fact]
    public void The_tests_example_passes()
    {
        StringWriter output = new(),
            errors = new();
        Assert.Equal(
            0,
            TestRunner.Run(Path.Combine(FindFolder(), "8-tests.smolt"), output, errors)
        );
    }
}
