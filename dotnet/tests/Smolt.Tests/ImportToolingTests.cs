using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>The editor's view into imported files: completion, hover, types and go to definition.</summary>
public class ImportToolingTests
{
    private static readonly string Folder = Path.GetFullPath(
        Path.Combine(Path.GetTempPath(), "smolt-import-tooling")
    );
    private static readonly string Main = Path.Combine(Folder, "main.smolt");
    private static readonly string ShapesPath = Path.Combine(Folder, "shapes.smolt");

    private const string Shapes = """
        // How many sides a square has.
        let sides = 4;

        // Squares a number.
        fun square(n) { return n * n; }

        class Circle {
          init(r) { self.r = r; }
          area() { return 3 * self.r ** 2; }
          static unit() { return Circle(1); }
        }

        let name = "shapes";
        """;

    private readonly Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase)
    {
        [ShapesPath] = Shapes,
    };

    private (LanguageService Service, int Line, int Column) At(string marked)
    {
        marked = marked.Replace("\r\n", "\n");
        int index = marked.IndexOf('|');
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        ImportedFiles imports = new(path =>
            files.GetValueOrDefault(
                path.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar)
            )
        );
        return (LanguageService.Create(marked.Remove(index, 1), Main, imports), line, column);
    }

    private string[] Members(string marked)
    {
        var (service, line, column) = At(marked);
        CompletionResult result = service.GetCompletions(line, column);
        Assert.True(result.IsMemberCompletion);
        return result.Items.Select(i => i.Label).ToArray();
    }

    [Fact]
    public void A_module_offers_the_globals_of_its_file()
    {
        Assert.Equal(
            ["Circle", "name", "sides", "square"],
            Members("import \"shapes.smolt\" as shapes;\nshapes.|")
        );
    }

    [Fact]
    public void Types_flow_out_of_an_imported_file()
    {
        const string import = "import \"shapes.smolt\" as shapes;\n";

        Assert.Contains("area", Members(import + "let c = shapes.Circle(2);\nc.|"));
        Assert.Equal(["unit"], Members(import + "shapes.Circle.|"));
        Assert.Contains("area", Members(import + "shapes.Circle.unit().|"));
        Assert.Contains("upper", Members(import + "shapes.name.|"));
    }

    [Fact]
    public void Hover_shows_the_declaration_and_documentation_from_the_file()
    {
        var (service, line, column) = At(
            "import \"shapes.smolt\" as shapes;\nprint(shapes.squ|are(2));"
        );
        HoverInfo? hover = service.GetHover(line, column);

        Assert.Equal("fun square(n)", hover?.Title);
        Assert.Contains("Squares a number.", hover?.Documentation);
        Assert.Contains("In shapes.smolt.", hover?.Documentation);
    }

    [Fact]
    public void Hover_on_the_module_name_shows_the_import()
    {
        var (service, line, column) = At("import \"shapes.smolt\" as shapes;\nprint(sha|pes);");

        Assert.Equal("import \"shapes.smolt\" as shapes", service.GetHover(line, column)?.Title);
    }

    [Fact]
    public void Go_to_definition_leads_into_the_imported_file()
    {
        var (service, line, column) = At(
            "import \"shapes.smolt\" as shapes;\nprint(shapes.si|des);"
        );
        SourceLocation? location = service.GetDefinition(line, column);

        Assert.Equal(new SourceLocation(2, 5, 5) { File = ShapesPath }, location);
    }

    [Fact]
    public void Signature_help_for_an_imported_function()
    {
        var (service, line, column) = At("import \"shapes.smolt\" as shapes;\nshapes.square(|");

        Assert.Equal(
            "square(n)",
            service.GetSignatureHelp(line, column)?.Signatures.Single().Label
        );
    }

    [Fact]
    public void Renaming_an_imported_name_is_refused()
    {
        var (service, line, column) = At(
            "import \"shapes.smolt\" as shapes;\nprint(shapes.si|des);"
        );

        Assert.Equal(
            "'sides' is declared in shapes.smolt; rename it there.",
            service.Rename(line, column, "count").Error
        );
    }

    [Fact]
    public void Missing_files_and_files_with_errors_are_reported()
    {
        files[Path.Combine(Folder, "broken.smolt")] = "let x = ;";
        var (service, _, _) = At(
            "import \"nowhere.smolt\" as a;\nimport \"broken.smolt\" as b;\nimport \"shapes.smolt\" as c;|"
        );

        Assert.Equal(
            [
                "[line 1] Error at \"nowhere.smolt\": Can't find 'nowhere.smolt'.",
                "[line 2] Error at \"broken.smolt\": 'broken.smolt' has errors, so it can't be imported.",
            ],
            service.GetImportDiagnostics().Select(d => d.ToString())
        );
    }

    [Fact]
    public void An_unsaved_script_has_no_imports_to_look_into()
    {
        LanguageService service = LanguageService.Create(
            "import \"shapes.smolt\" as shapes;\nshapes."
        );

        Assert.Empty(service.GetCompletions(2, 8).Items);
        Assert.Empty(service.GetImportDiagnostics());
    }

    [Fact]
    public void Files_that_import_each_other_do_not_loop()
    {
        files[Path.Combine(Folder, "a.smolt")] = "import \"main.smolt\" as main;\nlet a = 1;";
        files[Main] = "import \"a.smolt\" as a;\nlet m = a;";

        Assert.Contains("main", Members("import \"a.smolt\" as a;\nlet m = a;\na.|"));
        Assert.Contains("m", Members("import \"a.smolt\" as a;\nlet m = a;\na.main.|"));
    }

    [Fact]
    public void Import_and_as_are_documented_keywords()
    {
        Assert.NotNull(KeywordDocs.For("import"));
    }
}
