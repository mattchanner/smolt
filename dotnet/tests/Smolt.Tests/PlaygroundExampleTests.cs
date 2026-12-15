using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>
/// The playground's own examples (site/play/examples) run as the playground runs them, with the
/// safe built-ins and no imports, and the editor finds nothing in them.
/// </summary>
public class PlaygroundExampleTests
{
    private static string FindFolder()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string folder = Path.Combine(dir.FullName, "site", "play", "examples");
            if (Directory.Exists(folder))
                return folder;
        }

        throw new DirectoryNotFoundException("site/play/examples");
    }

    public static TheoryData<string> Examples() =>
        new(Directory.GetFiles(FindFolder(), "*.smolt").Select(Path.GetFileName).Order()!);

    [Theory]
    [MemberData(nameof(Examples))]
    public void Runs_without_errors(string name)
    {
        SmoltRunner runner = new();
        runner.Smolt.Imports = ImportPolicy.None;
        runner.Smolt.UseBuiltins(Builtins.Safe);
        RunResult result = runner.Run(File.ReadAllText(Path.Combine(FindFolder(), name)));

        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void Has_no_problems_in_the_editor(string name)
    {
        LanguageService service = LanguageService.Create(
            File.ReadAllText(Path.Combine(FindFolder(), name))
        );

        Assert.Empty(
            service.Analysis.Diagnostics.Concat(service.GetNameDiagnostics()).Select(d => d.Message)
        );
    }
}
