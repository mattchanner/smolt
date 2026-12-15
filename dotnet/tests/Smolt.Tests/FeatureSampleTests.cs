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
        new(
            Directory
                .GetFiles(FindFolder(), "*.smolt")
                .Select(Path.GetFileName)
                .Where(name => name is not ("parallel-requests.smolt" or "geometry.smolt"))
                .Order()!
        );

    // What host-enums.smolt needs a host to give it.
    public enum Status
    {
        Pending,
        Shipped,
        Delivered,
    }

    [Flags]
    public enum Access
    {
        None = 0,
        Read = 1,
        Write = 2,
    }

    public sealed class Order
    {
        public Status Status => Status.Shipped;
        public Access Access => Access.Read | Access.Write;
    }

    /// <summary>The host a sample needs: for host-enums.smolt, its enums and order; for dotnet-import.smolt, .NET namespaces.</summary>
    private static void Host(SmoltLang smolt, string name)
    {
        if (name == "dotnet-import.smolt")
            smolt.Imports = Runtime.ImportPolicy.DotNet;

        if (name != "host-enums.smolt")
            return;

        smolt.AddType<Status>();
        smolt.AddType<Access>();
        smolt.SetGlobal("order", new Order());
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Runs_without_errors(string name)
    {
        SmoltRunner runner = new();
        Host(runner.Smolt, name);
        runner.Smolt.BaseDirectory = Folder;
        RunResult result = runner.Run(File.ReadAllText(Path.Combine(Folder, name)));

        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Has_no_problems_in_the_editor(string name)
    {
        string path = Path.Combine(Folder, name);
        SmoltLang host = new(TextWriter.Null, TextWriter.Null);
        Host(host, name);
        LanguageService service = host.LanguageServiceFor(File.ReadAllText(path), path);

        string[] problems = service
            .Analysis.Diagnostics.Concat(service.GetNameDiagnostics())
            .Concat(service.GetImportDiagnostics())
            .Select(d => d.Message)
            .ToArray();

        // That sample reads a private name on purpose, to show the error.
        string[] expected =
            name == "private-names.smolt" ? ["'_places' is private to the module 'geometry'."] : [];
        Assert.Equal(expected, problems);
    }

    /// <summary>
    /// Samples whose every print is on one line with what it prints in a comment after it.
    /// </summary>
    [Theory]
    [InlineData("bitwise.smolt")]
    [InlineData("bytes.smolt")]
    [InlineData("errors.smolt")]
    [InlineData("list-helpers.smolt")]
    [InlineData("strings-and-numbers.smolt")]
    [InlineData("data-classes.smolt")]
    [InlineData("collection-for.smolt")]
    [InlineData("union-hints.smolt")]
    [InlineData("traits.smolt")]
    public void A_sample_prints_what_the_comment_on_each_print_says(string name)
    {
        string source = File.ReadAllText(Path.Combine(Folder, name));
        string[] expected = source
            .Split('\n')
            .Where(line => line.StartsWith("print(", StringComparison.Ordinal))
            .Select(line =>
                line[(line.LastIndexOf("// ", StringComparison.Ordinal) + 3)..].TrimEnd()
            )
            .ToArray();

        RunResult result = SmoltRunner.RunOnce(source);

        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        Assert.Equal(expected, result.Output);
    }

    [Fact]
    public void The_enums_sample_prints_what_its_comments_say()
    {
        RunResult result = SmoltRunner.RunOnce(
            File.ReadAllText(Path.Combine(Folder, "enums.smolt"))
        );

        Assert.Equal(
            [
                "Shipped",
                "true",
                "false",
                "enum",
                "Shipped 1",
                "2",
                "[Pending, Shipped, Delivered]",
                "Delivered",
                "nil",
                "true",
                "Pending: waiting",
                "Shipped: on its way",
                "Delivered: here",
                "Map {Shipped: 2, Pending: 1}",
                "{\"status\":\"Shipped\"}",
            ],
            result.Output
        );
    }

    [Fact]
    public void The_host_enums_sample_prints_what_its_comments_say()
    {
        SmoltRunner runner = new();
        Host(runner.Smolt, "host-enums.smolt");

        RunResult result = runner.Run(File.ReadAllText(Path.Combine(Folder, "host-enums.smolt")));

        Assert.Equal(
            [
                "Shipped",
                "true",
                "false",
                "true",
                "enum",
                "  Pending",
                "* Shipped",
                "  Delivered",
                "Delivered",
                "Read, Write",
                "true",
                "true",
                "Shipped 1",
                "Delivered",
            ],
            result.Output
        );
    }

    [Fact]
    public void The_dotnet_import_sample_prints_what_its_comments_say()
    {
        SmoltRunner runner = new();
        Host(runner.Smolt, "dotnet-import.smolt");

        RunResult result = runner.Run(
            File.ReadAllText(Path.Combine(Folder, "dotnet-import.smolt"))
        );

        Assert.Equal(
            ["Hello, world", "12", "true", "7", "01:30:00", "Friday", "0", "HELLO, WORLD"],
            result.Output
        );
    }

    [Fact]
    public void The_testing_sample_passes_its_tests()
    {
        StringWriter output = new(),
            errors = new();
        Assert.Equal(0, TestRunner.Run(Path.Combine(Folder, "testing.smolt"), output, errors));
        Assert.EndsWith("4 passed", output.ToString().TrimEnd());
    }
}
