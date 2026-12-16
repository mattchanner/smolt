using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>The editor's Modules panel: the script's declarations, what it imports, and the built-ins, with help.</summary>
public class ModulesPanelTests
{
    private static readonly string Folder = Path.GetFullPath(
        Path.Combine(Path.GetTempPath(), "smolt-modules-panel")
    );
    private static readonly string Main = Path.Combine(Folder, "main.smolt");
    private static readonly string ShapesPath = Path.Combine(Folder, "shapes.smolt");

    private const string Shapes = """
        // Squares a number.
        fun square(n) { return n * n; }

        class Circle {
          init(r) { self.r = r; }
          area() { return 3 * self.r ** 2; }
        }

        // Private to the file, so left out of the panel.
        fun _helper() { return 1; }
        """;

    private static IReadOnlyList<ModuleItem> Modules(
        string source,
        string? path = null,
        ImportedFiles? imports = null
    ) => LanguageService.Create(source, path ?? Main, imports ?? InMemory()).GetModules();

    private static ImportedFiles InMemory() =>
        new(
            path =>
                string.Equals(path, ShapesPath, StringComparison.OrdinalIgnoreCase) ? Shapes : null,
            new ModuleLocator(null, [])
        );

    private static ModuleItem Child(ModuleItem parent, string name) =>
        parent.Children.Single(c => c.Name == name);

    private static ModuleItem Builtin(string name) => Child(LanguageService.BuiltinModules, name);

    [Fact]
    public void Lists_the_script_then_its_imports_then_the_built_ins()
    {
        IReadOnlyList<ModuleItem> modules = Modules(
            """
            import "shapes.smolt" as shapes;
            import "nowhere.smolt" as nowhere;
            let x = 1;
            """
        );

        Assert.Equal(["main.smolt", "shapes", "nowhere", "Built-in"], modules.Select(m => m.Name));
        Assert.Equal(
            [
                ModuleItemKind.Script,
                ModuleItemKind.Module,
                ModuleItemKind.Module,
                ModuleItemKind.Section,
            ],
            modules.Select(m => m.Kind)
        );
    }

    [Fact]
    public void The_script_lists_its_declarations_with_their_help_and_lines()
    {
        ModuleItem script = Modules(
            """
            // Greets someone.
            fun greet(name) {
              print("hi " + name);
            }

            class Box {
              open() { return 1; }
            }
            """
        )[0];

        ModuleItem greet = Child(script, "greet");
        Assert.Equal(ModuleItemKind.Function, greet.Kind);
        Assert.Equal("(name)", greet.Detail);
        Assert.StartsWith("Greets someone.", greet.Documentation);
        Assert.Contains("greet(name)", greet.Signatures[0]);
        Assert.Equal((2, 4), (greet.StartLine, greet.EndLine));
        Assert.Null(greet.Location!.File);

        ModuleItem box = Child(script, "Box");
        Assert.True(box.StartsExpanded);
        Assert.Equal(ModuleItemKind.Method, Child(box, "open").Kind);
    }

    [Fact]
    public void An_imported_script_lists_its_declarations_where_they_are()
    {
        ModuleItem shapes = Modules("import \"shapes.smolt\" as shapes;")[1];

        Assert.Equal("shapes.smolt", shapes.Detail);
        Assert.Equal(["import \"shapes.smolt\" as shapes"], shapes.Signatures);
        Assert.Equal(["square", "Circle"], shapes.Children.Select(c => c.Name));
        Assert.Equal(ShapesPath, shapes.Location!.File);

        ModuleItem square = Child(shapes, "square");
        Assert.StartsWith("Squares a number.", square.Documentation);
        Assert.Equal(ShapesPath, square.Location!.File);
        Assert.Equal(2, square.Location.Line);
        Assert.Equal(
            ["init", "area"],
            Child(shapes, "Circle")
                .Children.Where(c => c.Kind == ModuleItemKind.Method)
                .Select(c => c.Name)
        );
    }

    [Fact]
    public void An_import_that_cannot_be_found_says_so()
    {
        ModuleItem nowhere = Modules("import \"nowhere.smolt\" as nowhere;")[1];

        Assert.Equal("nowhere.smolt, not found", nowhere.Detail);
        Assert.Equal("Can't find 'nowhere.smolt'.", nowhere.Documentation);
        Assert.Empty(nowhere.Children);
    }

    [Fact]
    public void An_imported_assembly_lists_its_functions_as_the_script_calls_them()
    {
        string main = Path.Combine(AppContext.BaseDirectory, "main.smolt");
        ModuleItem shapes = Modules(
            "import \"Smolt.Tests.Modules\" as shapes;",
            main,
            new ImportedFiles(_ => null, new ModuleLocator(null, []))
        )[1];

        Assert.Equal("Smolt.Tests.Modules", shapes.Detail);
        ModuleItem area = Child(shapes, "area");
        Assert.Equal(ModuleItemKind.Function, area.Kind);
        Assert.All(area.Signatures, s => Assert.StartsWith("shapes.area(", s));
        Assert.Equal(
            "Returns the area of a rectangle, or of a square when only one side is given.",
            area.Documentation
        );
        Assert.StartsWith("Returns a Circle:", Child(shapes, "circle").Returns);

        ModuleItem sides = Child(shapes, "squareSides");
        Assert.Equal(ModuleItemKind.Value, sides.Kind);
        Assert.Equal("= 4", sides.Detail);
        Assert.Equal("The number of sides of a square.", sides.Documentation);
    }

    [Fact]
    public void Built_in_modules_come_first_in_name_order_then_the_functions()
    {
        IReadOnlyList<ModuleItem> builtins = LanguageService.BuiltinModules.Children;

        string[] modules = builtins
            .TakeWhile(b => b.Kind == ModuleItemKind.Module)
            .Select(b => b.Name)
            .ToArray();
        Assert.Equal(
            [
                "Bytes",
                "Compress",
                "Date",
                "Dir",
                "Env",
                "Error",
                "File",
                "Http",
                "Json",
                "Log",
                "Math",
                "OAuth",
                "Path",
                "Random",
                "Regex",
                "Shell",
            ],
            modules
        );
        Assert.All(builtins.Skip(modules.Length), b =>
            Assert.Equal(ModuleItemKind.Function, b.Kind)
        );
        Assert.Contains(builtins, b => b.Name == "range");
        Assert.True(LanguageService.BuiltinModules.StartsExpanded);
        Assert.False(Builtin("Http").StartsExpanded);
    }

    [Fact]
    public void A_built_in_function_shows_how_to_call_it_and_what_it_returns()
    {
        ModuleItem get = Child(Builtin("Http"), "get");

        Assert.Equal(["Http.get(url)", "Http.get(url, options)"], get.Signatures);
        Assert.Equal("(url, options)", get.Detail);
        Assert.Equal("Sends a GET request and returns the response.", get.Documentation);
        Assert.StartsWith("Returns a HttpResponse:", get.Returns);
        Assert.Contains("\n  status: The status code, such as 200 or 404.", get.Returns);
        Assert.Contains("\n  json()", get.Returns);
    }

    [Fact]
    public void A_built_in_constant_shows_its_value()
    {
        ModuleItem pi = Child(Builtin("Math"), "PI");

        Assert.Equal(ModuleItemKind.Value, pi.Kind);
        Assert.StartsWith("= 3.14", pi.Detail);
        Assert.Equal("Returns a number.", Child(Builtin("Math"), "abs").Returns);
    }
}
