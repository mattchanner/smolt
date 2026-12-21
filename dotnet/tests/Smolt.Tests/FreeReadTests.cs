using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>GetFreeReads lists what a script reads from the host without running it.</summary>
public class FreeReadTests
{
    private static IReadOnlyList<(string Name, string Path, FreeReadKind Kind)> Reads(string source)
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.SetGlobal("plate", "p");
        smolt.SetGlobal("group", "g");
        smolt.SetGlobal("CPM", 1.0);
        return smolt
            .LanguageServiceFor(source)
            .GetFreeReads()
            .Select(r => (r.Name, string.Join(".", r.Path), r.Kind))
            .ToList();
    }

    [Fact]
    public void Host_globals_and_their_member_paths_are_reported()
    {
        Assert.Equal(
            [
                ("plate", "hcMean", FreeReadKind.Host),
                ("CPM", "", FreeReadKind.Host),
                ("plate", "hcMean", FreeReadKind.Host),
                ("plate", "lcMean", FreeReadKind.Host),
            ],
            Reads("let x = 100 * (plate.hcMean - CPM) / (plate.hcMean - plate.lcMean)")
        );
    }

    [Theory]
    [InlineData("group.CPM.filter({ role: \"x\" }).median()", "group", "CPM.filter")]
    [InlineData("plate?.a.b", "plate", "a.b")]
    [InlineData("plate[0].a", "plate", "")]
    public void Member_paths_stop_at_calls_and_indexes(string source, string name, string path)
    {
        Assert.Equal([(name, path, FreeReadKind.Host)], Reads(source));
    }

    [Fact]
    public void Names_the_script_declares_are_not_free()
    {
        Assert.Equal(
            [("print", "", FreeReadKind.Builtin)],
            Reads("let plate = 1\nfun f(CPM) { return CPM }\nprint(plate + f(2))")
        );
    }

    [Fact]
    public void Lambda_parameters_and_map_keys_are_not_free()
    {
        Assert.Empty(Reads("[1].map(x => x.y)\nlet m = { CPM: 1 }"));
    }

    [Fact]
    public void Builtins_and_undeclared_names_are_told_apart()
    {
        Assert.Equal(
            [
                ("Math", "sqrt", FreeReadKind.Builtin),
                ("CPM", "", FreeReadKind.Host),
                ("nope", "", FreeReadKind.Undeclared),
            ],
            Reads("Math.sqrt(CPM) + nope")
        );
    }

    [Fact]
    public void Assignment_is_not_a_read_but_compound_assignment_is()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        IReadOnlyList<FreeRead> reads = smolt
            .LanguageServiceFor("total = 1\ntotal += 1")
            .GetFreeReads();

        FreeRead read = Assert.Single(reads);
        Assert.Equal(("total", FreeReadKind.Undeclared, 2), (read.Name, read.Kind, read.Line));
    }

    [Fact]
    public void A_script_with_syntax_errors_has_no_free_reads()
    {
        Assert.Empty(Reads("let = ("));
    }

    [Fact]
    public void Reads_are_in_source_order_with_positions()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.SetGlobal("plate", "p");
        smolt.SetGlobal("CPM", 1.0);

        IReadOnlyList<FreeRead> reads = smolt.LanguageServiceFor("plate.a\n  CPM").GetFreeReads();

        Assert.Equal(
            [("plate", 1, 1), ("CPM", 2, 3)],
            reads.Select(r => (r.Name, r.Line, r.Column))
        );
    }

    [Fact]
    public void Reads_of_the_same_path_are_equal()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.SetGlobal("plate", "p");
        List<FreeRead> reads =
        [
            .. smolt
                .LanguageServiceFor("let x = plate.hcMean + plate.hcMean")
                .GetFreeReads()
                .Select(r => r with { Line = 1, Column = 1 }),
        ];

        Assert.Equal(2, reads.Count);
        Assert.Equal(reads[0], reads[1]);
        Assert.Equal(reads[0].GetHashCode(), reads[1].GetHashCode());
        Assert.Single(reads.Distinct());
    }
}
