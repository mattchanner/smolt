using Smolt.Runtime;

namespace Smolt.Tests;

/// <summary>A host choosing which built-ins its scripts have and what they may import.</summary>
public sealed class CapabilityTests : IDisposable
{
    private readonly string folder = Path.Combine(
        AppContext.BaseDirectory,
        "capability-tests",
        Guid.NewGuid().ToString("N")
    );
    private readonly StringWriter output = new(),
        errors = new();

    public CapabilityTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private SmoltLang Create() =>
        new(output, errors) { BaseDirectory = folder, Locator = new ModuleLocator(null, []) };

    [Fact]
    public void Only_the_chosen_built_ins_are_defined()
    {
        SmoltLang smolt = Create();
        smolt.UseBuiltins(Builtins.Safe);

        smolt.Run(
            """
            print(Math.sqrt(16))
            print(Json.stringify([1]))
            File.read("secrets.txt")
            """
        );

        Assert.Equal("4\n[1]\n", output.ToString().Replace("\r\n", "\n"));
        Assert.Equal("'File' isn't available to this script.", smolt.Diagnostics.Single().Message);
        Assert.Equal(3, smolt.Diagnostics.Single().Line);
    }

    [Fact]
    public void Safe_leaves_out_what_reaches_outside_the_script()
    {
        Assert.DoesNotContain(Builtins.Safe, name =>
            name is "File" or "Dir" or "Env" or "Shell" or "Http" or "OAuth" or "input"
        );
        Assert.All(Builtins.Safe, name => Assert.NotNull(Builtins.Find(name)));
    }

    [Fact]
    public void The_hosts_own_values_stay_and_survive_a_reset()
    {
        SmoltLang smolt = Create();
        smolt.SetGlobal("limit", 3);
        smolt.UseBuiltins(["print", "str"]);
        smolt.Reset();

        smolt.Run("print(str(limit))\nprint(Math.PI)");

        Assert.Equal("3\n", output.ToString().Replace("\r\n", "\n"));
        Assert.Equal("'Math' isn't available to this script.", smolt.Diagnostics.Single().Message);
    }

    [Fact]
    public void A_built_in_can_be_given_back()
    {
        SmoltLang smolt = Create();
        smolt.UseBuiltins(["print", "str"]);
        smolt.UseBuiltins(["print", "str", "Math"]);

        smolt.Run("print(Math.abs(-2))");

        Assert.False(smolt.HasRuntimeError, errors.ToString());
    }

    [Fact]
    public void Imported_files_get_the_same_built_ins()
    {
        File.WriteAllText(
            Path.Combine(folder, "reader.smolt"),
            "fun read() { return File.read(\"x\") }"
        );
        SmoltLang smolt = Create();
        smolt.UseBuiltins(Builtins.Safe);

        smolt.Run("import \"reader.smolt\" as reader\nreader.read()");

        Assert.Equal("'File' isn't available to this script.", smolt.Diagnostics.Last().Message);
    }

    [Fact]
    public void An_unknown_name_is_refused()
    {
        Assert.Equal(
            "There is no built-in named 'Files'. (Parameter 'names')",
            Assert.Throws<ArgumentException>(() => Create().UseBuiltins(["Files"])).Message
        );
    }

    [Fact]
    public void Imports_can_be_limited_to_scripts_or_turned_off()
    {
        File.WriteAllText(Path.Combine(folder, "shapes.smolt"), "let sides = 4");
        File.Copy(
            Path.Combine(AppContext.BaseDirectory, "Smolt.Tests.Modules.dll"),
            Path.Combine(folder, "Geometry.dll")
        );

        SmoltLang scripts = Create();
        scripts.Imports = ImportPolicy.Scripts;
        scripts.Run("import \"shapes.smolt\" as shapes\nprint(shapes.sides)");
        Assert.False(scripts.HasRuntimeError, errors.ToString());
        scripts.Run("import \"Geometry.dll\" as geo");
        Assert.Equal(
            "This script can't import .NET assemblies such as 'Geometry.dll'.",
            scripts.Diagnostics.Single().Message
        );

        SmoltLang none = Create();
        none.Imports = ImportPolicy.None;
        none.Run("import \"shapes.smolt\" as shapes");
        Assert.Equal("This script can't import other files.", none.Diagnostics.Single().Message);
    }
}
