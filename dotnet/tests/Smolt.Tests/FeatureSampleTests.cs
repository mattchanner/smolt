using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Each file in samples/features runs cleanly and has nothing for the editor to report.</summary>
public class FeatureSampleTests
{
    private static readonly string Folder = FindFolder();

    private static string FindFolder()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string folder = Path.Combine(dir.FullName, "samples", "features");
            if (Directory.Exists(folder))
                return folder;
        }

        throw new DirectoryNotFoundException("samples/features");
    }

    // parallel-requests needs the internet, and geometry is a module the others import.
    public static TheoryData<string> Samples() =>
        new(Directory.GetFiles(FindFolder(), "*.smolt")
            .Select(Path.GetFileName)
            .Where(name => name is not ("parallel-requests.smolt" or "geometry.smolt"))
            .Order()!);

    [Theory]
    [MemberData(nameof(Samples))]
    public void Runs_without_errors(string name)
    {
        SmoltRunner runner = new();
        runner.Smolt.BaseDirectory = Folder;
        RunResult result = runner.Run(File.ReadAllText(Path.Combine(Folder, name)));

        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Has_no_problems_in_the_editor(string name)
    {
        string path = Path.Combine(Folder, name);
        LanguageService service = LanguageService.Create(File.ReadAllText(path), path);

        string[] problems = service.Analysis.Diagnostics.Concat(service.GetNameDiagnostics()).Concat(service.GetImportDiagnostics())
            .Select(d => d.Message).ToArray();

        // That sample reads a private name on purpose, to show the error.
        string[] expected = name == "private-names.smolt" ? ["'_places' is private to the module 'geometry'."] : [];
        Assert.Equal(expected, problems);
    }

    [Fact]
    public void The_testing_sample_passes_its_tests()
    {
        StringWriter output = new(), errors = new();
        Assert.Equal(0, TestRunner.Run(Path.Combine(Folder, "testing.smolt"), output, errors));
        Assert.EndsWith("4 passed", output.ToString().TrimEnd());
    }
}
