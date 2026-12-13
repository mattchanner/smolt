using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>
/// Modules written in .NET, imported from an assembly, and how imports find their files:
/// beside the script, in its modules folder, in the user's modules folder and on SMOLT_PATH.
/// </summary>
public sealed class ModuleTests : IDisposable
{
    private const string AssemblyName = "Smolt.Tests.Modules.dll";

    private readonly string folder = Path.Combine(AppContext.BaseDirectory, "module-tests", Guid.NewGuid().ToString("N"));

    public ModuleTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string Folder(string name)
    {
        string path = Path.Combine(folder, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static void CopyModule(string to) =>
        File.Copy(Path.Combine(AppContext.BaseDirectory, AssemblyName), Path.Combine(to, AssemblyName), overwrite: true);

    private static void Write(string path, string source)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, source.Replace("\r\n", "\n"));
    }

    private RunResult Run(string source, ModuleLocator? locator = null)
    {
        SmoltRunner runner = new();
        runner.Smolt.BaseDirectory = folder;
        if (locator != null)
            runner.Smolt.Locator = locator;
        return runner.Run(source);
    }

    /// <summary>Runs with the test module beside the script, imported as shapes.</summary>
    private RunResult RunWithShapes(string source)
    {
        CopyModule(folder);
        return Run($"import \"{AssemblyName}\" as shapes;\n" + source);
    }

    [Fact]
    public void An_assembly_module_offers_its_functions_and_values()
    {
        RunResult result = RunWithShapes("""
            print(shapes);
            print(shapes.squareSides);
            print(shapes.area(3));
            print(shapes.area(3, 4));
            """);

        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        Assert.Equal(["<module Shapes>", "4", "9", "12"], result.Output);
    }

    [Fact]
    public void Objects_a_module_returns_have_properties_and_methods_and_go_back_in()
    {
        RunResult result = RunWithShapes("""
            let c = shapes.circle(2);
            print(c);
            print(type(c));
            print(c.radius);
            print(c.scale(3).radius);
            print(shapes.totalRadius([c, shapes.circle(1)]));
            print(shapes.made);
            """);

        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        Assert.Equal(["Circle(2)", "object", "2", "6", "3", "2"], result.Output);
    }

    [Fact]
    public void Lists_and_maps_passed_in_are_the_scripts_own()
    {
        RunResult result = RunWithShapes("""
            let names = Map([["square", 0], ["hexagon", 0]]);
            shapes.label(names);
            print(names);
            let items = [1];
            print(shapes.push(items, "two") == items);
            print(items);
            """);

        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        Assert.Equal(["Map {\"square\": 6, \"hexagon\": 7}", "true", "[1, \"two\"]"], result.Output);
    }

    [Fact]
    public void Dotnet_collections_come_back_as_lists_maps_and_sets()
    {
        RunResult result = RunWithShapes("print(shapes.made3());");

        Assert.Equal(["[[1, 2], Map {\"a\": 1, \"b\": nil}, Set {\"x\"}]"], result.Output);
    }

    [Fact]
    public void Values_a_module_cannot_look_into_reach_it_as_handles()
    {
        RunResult result = RunWithShapes("""
            print(shapes.kind(1));
            print(shapes.kind(nil));
            print(shapes.kind([]));
            print(shapes.kind(() => 1));
            """);

        Assert.Equal(["Decimal", "null", "ScriptList", "ScriptValue"], result.Output);
    }

    [Fact]
    public void The_script_context_is_filled_in_and_not_an_argument()
    {
        RunResult result = RunWithShapes("print(shapes.where(\"data.txt\"));");

        Assert.Equal([Path.Combine(folder, "data.txt")], result.Output);
    }

    [Fact]
    public void Script_errors_from_a_module_can_be_caught()
    {
        RunResult result = RunWithShapes("""
            try { shapes.fail("no shapes today"); } catch (e) { print(e); }
            try { shapes.crash(); } catch (e) { print(e); }
            """);

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["no shapes today", "Shapes.crash failed: boom"], result.Output);
    }

    [Fact]
    public void Wrong_arguments_say_what_was_expected()
    {
        Assert.Contains("Shapes.area expects a number for width but got string.", RunWithShapes("shapes.area(\"wide\");").Errors);
        Assert.Contains("Expected 1 or 2 arguments but got 3.", RunWithShapes("shapes.area(1, 2, 3);").Errors);
        Assert.Contains("Shapes.totalRadius expects a list for circles but got nil.", RunWithShapes("shapes.totalRadius(nil);").Errors);
        Assert.Contains("Shapes has no 'nope'.", RunWithShapes("shapes.nope;").Errors);
    }

    [Fact]
    public void A_bare_name_finds_an_assembly_in_the_modules_folder()
    {
        CopyModule(Folder("modules"));

        RunResult result = Run("""
            import "Smolt.Tests.Modules" as shapes;
            print(shapes.area(2));
            """);

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["4"], result.Output);
    }

    [Fact]
    public void A_bare_name_finds_a_script_before_an_assembly_and_the_scripts_folder_first()
    {
        Write(Path.Combine(folder, "modules", "tools.smolt"), "let where = \"modules\";");
        Write(Path.Combine(folder, "tools.smolt"), "let where = \"beside\";");
        Write(Path.Combine(Folder("user"), "tools.smolt"), "let where = \"user\";");

        RunResult result = Run("import \"tools\" as tools; print(tools.where);",
            new ModuleLocator(Path.Combine(folder, "user"), []));

        Assert.Equal(["beside"], result.Output);
    }

    [Fact]
    public void The_user_folder_comes_before_smolt_path()
    {
        Write(Path.Combine(Folder("user"), "tools.smolt"), "let where = \"user\";");
        Write(Path.Combine(Folder("path"), "tools.smolt"), "let where = \"path\";");
        Write(Path.Combine(Folder("other"), "extra.smolt"), "let where = \"other\";");
        ModuleLocator locator = new(Path.Combine(folder, "user"), [Path.Combine(folder, "path"), Path.Combine(folder, "other")]);

        RunResult result = Run("""
            import "tools.smolt" as tools;
            import "extra" as extra;
            print(tools.where);
            print(extra.where);
            """, locator);

        Assert.Equal(["user", "other"], result.Output);
    }

    [Fact]
    public void A_name_that_is_nowhere_says_where_it_was_looked_for()
    {
        string errors = Run("import \"nowhere\" as n;", new ModuleLocator(Path.Combine(folder, "user"), [])).Errors;

        Assert.Contains($"Can't find the module 'nowhere'. Looked in {folder}, {Path.Combine(folder, "modules")}, {Path.Combine(folder, "user")}.", errors);
    }

    [Fact]
    public void Smolt_path_is_split_like_path()
    {
        string path = string.Join(Path.PathSeparator, "one", " two ", "");
        string? before = System.Environment.GetEnvironmentVariable(ModuleLocator.PathVariable);
        System.Environment.SetEnvironmentVariable(ModuleLocator.PathVariable, path);
        try
        {
            Assert.Equal(["one", "two"], ModuleLocator.FromEnvironment().PathFolders);
        }
        finally
        {
            System.Environment.SetEnvironmentVariable(ModuleLocator.PathVariable, before);
        }
    }

    [Fact]
    public void An_assembly_without_modules_is_an_error()
    {
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Smolt.Modules.dll"), Path.Combine(folder, "Contract.dll"));
        File.WriteAllText(Path.Combine(folder, "Junk.dll"), "not an assembly");

        Assert.Contains("'Contract.dll' has no Smolt modules.", Run("import \"Contract.dll\" as c;").Errors);
        Assert.Contains("Can't load 'Junk.dll'", Run("import \"Junk.dll\" as j;").Errors);
    }

    [Fact]
    public void Several_modules_in_one_assembly_are_reached_through_its_name()
    {
        NativeType math = NativeModules.TypeOfModule(typeof(StandardLibrary.MathModule));
        NativeType random = NativeModules.TypeOfModule(typeof(StandardLibrary.RandomModule));

        NativeType both = AssemblyModules.Combine("Library", [math, random]);

        Assert.Equal(["Math", "Random"], both.Properties.Select(p => p.Name));
        Assert.Same(math, both.FindProperty("Math")!.Module);
    }

    // ---- The editor ----

    private LanguageService Service(string source)
    {
        CopyModule(folder);
        return LanguageService.Create(source.Replace("\r\n", "\n"), Path.Combine(folder, "main.smolt"),
            new ImportedFiles(locator: new ModuleLocator(null, [])));
    }

    [Fact]
    public void The_editor_completes_and_describes_an_assembly_module()
    {
        LanguageService service = Service($"import \"{AssemblyName}\" as shapes;\nshapes.");

        CompletionResult completions = service.GetCompletions(2, 8);
        Assert.Contains(completions.Items, i => i.Label == "area" && i.Detail == "area(width)\narea(width, height)");
        Assert.Contains(completions.Items, i => i.Label == "squareSides" && i.Detail == "squareSides = 4");
        Assert.Contains(completions.Items, i => i.Label == "made");

        Assert.Empty(service.GetImportDiagnostics());
    }

    [Fact]
    public void The_editor_hovers_on_assembly_module_functions()
    {
        LanguageService service = Service($"import \"{AssemblyName}\" as shapes;\nshapes.area(1);");

        HoverInfo? hover = service.GetHover(2, 9);
        Assert.Equal("area(width)\narea(width, height)", hover?.Title);
        Assert.Equal("Returns the area of a rectangle, or of a square when only one side is given.", hover?.Documentation);
    }

    [Fact]
    public void The_editor_completes_an_object_a_module_function_returns()
    {
        LanguageService service = Service($"import \"{AssemblyName}\" as shapes;\nlet c = shapes.circle(1).scale(2);\nc.");

        string[] labels = service.GetCompletions(3, 3).Items.Select(i => i.Label).ToArray();
        Assert.Equal(["area", "radius", "scale"], labels);
    }

    [Fact]
    public void The_editor_completes_an_http_response()
    {
        LanguageService service = LanguageService.Create("let r = Http.get(\"http://x\");\nr.");

        Assert.Equal(["headers", "json", "ok", "status", "text"], service.GetCompletions(2, 3).Items.Select(i => i.Label));
    }

    [Fact]
    public void The_editor_reports_an_assembly_it_cannot_load()
    {
        File.WriteAllText(Path.Combine(folder, "Junk.dll"), "not an assembly");

        Diagnostic problem = Assert.Single(Service("import \"Junk.dll\" as j;").GetImportDiagnostics());
        Assert.StartsWith("Can't load 'Junk.dll'", problem.Message);
    }
}
