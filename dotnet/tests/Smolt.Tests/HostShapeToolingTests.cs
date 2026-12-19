using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>The editor knows the keys of a map a script passes where the host takes a record or class.</summary>
public class HostShapeToolingTests
{
    private static readonly string[] HostNames =
    [
        "monster",
        "world",
        "Node",
        "Holder",
        "each",
        "person",
    ];

    internal static SmoltLang Host()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.SetGlobal("monster", (string id, MonsterDefinition d) => { });
        smolt.SetGlobal("world", new Registry());
        smolt.AddType<Node>();
        smolt.AddType<Holder>();
        smolt.SetGlobal("each", (Func<Mob, object?> f) => { });
        smolt.SetGlobal("person", (Person p) => { });
        return smolt;
    }

    private static (LanguageService Service, int Line, int Column) At(string marked)
    {
        // The last '|', so a '|>' before it stays.
        int index = marked.LastIndexOf('|');
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        return (Host().LanguageServiceFor(marked.Remove(index, 1)), line, column);
    }

    private static IReadOnlyList<CompletionItem> Complete(string marked)
    {
        var (service, line, column) = At(marked);
        return service.GetCompletions(line, column).Items;
    }

    private static string[] Labels(string marked) =>
        Complete(marked).Select(i => i.Label).ToArray();

    [Fact]
    public void Keys_complete_in_a_map_passed_to_a_host_function()
    {
        IReadOnlyList<CompletionItem> items = Complete("monster(\"g\", { |})");

        Assert.Equal(["glyph", "hp", "colour", "act", "speed"], items.Select(i => i.Label));
        Assert.All(items, i => Assert.Equal(CompletionKind.Constant, i.Kind));
    }

    [Fact]
    public void Keys_already_written_are_left_out()
    {
        Assert.Equal(["glyph", "colour", "act", "speed"], Labels("monster(\"g\", { hp: 1, | })"));
    }

    [Fact]
    public void Keys_complete_for_methods_and_constructors()
    {
        string[] keys = ["glyph", "hp", "colour", "act", "speed"];

        Assert.Equal(keys, Labels("world.monster(\"g\", { |})"));
        Assert.Equal(keys, Labels("Holder({ |})"));
    }

    [Fact]
    public void Nested_records_complete_their_own_keys()
    {
        Assert.Equal(["name", "next"], Labels("Node(\"a\", { |})"));
    }

    [Theory]
    [InlineData("let m = { |}")]
    [InlineData("fun f(x) {}\nf({ |})")]
    public void A_map_that_isnt_a_host_argument_completes_as_before(string marked)
    {
        int index = marked.LastIndexOf('|');
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        string[] plain = LanguageService
            .Create(marked.Remove(index, 1))
            .GetCompletions(line, column)
            .Items.Select(i => i.Label)
            .ToArray();

        // The host's own globals are offered too; everything else is as without a host.
        Assert.Equal(plain, Labels(marked).Except(HostNames));
    }

    [Fact]
    public void After_a_keys_colon_values_complete()
    {
        string[] labels = Labels("monster(\"g\", { act: |})");

        Assert.Contains("monster", labels);
        Assert.DoesNotContain("glyph", labels);
    }

    [Fact]
    public void A_named_argument_finds_its_parameter()
    {
        Assert.Equal(
            ["glyph", "hp", "colour", "act", "speed"],
            Labels("monster(id: \"g\", d: { |})")
        );
    }

    [Fact]
    public void A_piped_call_counts_the_piped_value()
    {
        Assert.Equal(["glyph", "hp", "colour", "act", "speed"], Labels("\"g\" |> monster({ |})"));
    }

    [Fact]
    public void Hover_on_a_key_shows_its_type_and_doc()
    {
        var (service, line, column) = At("monster(\"g\", { spe|ed: 2 })");

        HoverInfo? hover = service.GetHover(line, column);

        Assert.NotNull(hover);
        string text = hover.Title + "\n" + hover.Documentation;
        Assert.Contains("speed: number", text);
        Assert.Contains("How fast.", text);
    }

    [Fact]
    public void An_unknown_key_is_a_warning()
    {
        string source = "monster(\"g\", { glyph: \"g\", hp: 1, atack: 2 })";

        Diagnostic warning = Assert.Single(Host().LanguageServiceFor(source).GetNameDiagnostics());

        Assert.True(warning.IsWarning);
        Assert.Equal(
            "MonsterDefinition has no 'atack'. Its keys: glyph, hp, colour, act, speed.",
            warning.Message
        );
        Assert.Equal(1, warning.Line);
        Assert.Equal(source.IndexOf("atack", StringComparison.Ordinal) + 1, warning.Column);
        Assert.Equal(5, warning.Length);
    }

    [Fact]
    public void Known_keys_in_any_case_are_not_warned_about()
    {
        string source = "monster(\"g\", { Glyph: \"g\", hp: 1, \"speed\": 2 })";

        Assert.Empty(Host().LanguageServiceFor(source).GetNameDiagnostics());
    }

    [Fact]
    public void A_key_a_narrower_constructor_takes_is_not_warned_about()
    {
        Assert.Empty(Host().LanguageServiceFor("person({ name: \"x\" })").GetNameDiagnostics());
    }

    [Fact]
    public void A_named_argument_matches_its_parameter_in_any_case()
    {
        Assert.Equal(
            ["glyph", "hp", "colour", "act", "speed"],
            Labels("monster(id: \"g\", D: { |})")
        );
    }

    [Fact]
    public void An_any_hint_still_wins()
    {
        Assert.DoesNotContain("hp", Labels("each((m: any) => m.|)"));
    }

    [Fact]
    public void A_rest_parameter_isnt_typed_by_the_delegate()
    {
        Assert.DoesNotContain("hp", Labels("each((...rest) => rest.|)"));
    }

    [Fact]
    public void A_hosts_method_warns_about_an_unknown_key()
    {
        string source = "world.monster(\"g\", { glyph: \"g\", hp: 1, foo: 2 })";

        Diagnostic warning = Assert.Single(Host().LanguageServiceFor(source).GetNameDiagnostics());

        Assert.StartsWith("MonsterDefinition has no 'foo'.", warning.Message);
    }

    [Fact]
    public void A_receiver_that_may_have_changed_gives_no_warning()
    {
        string source = "let w = world\nw = 1\nw.monster(\"g\", { glyph: \"g\", hp: 1, foo: 2 })";

        Assert.Empty(Host().LanguageServiceFor(source).GetNameDiagnostics());
    }

    [Fact]
    public void A_lambdas_block_in_a_host_call_completes_as_a_block()
    {
        string[] labels = Labels("monster(\"g\", x => { | })");

        Assert.Contains("monster", labels);
        Assert.DoesNotContain("glyph", labels);
    }

    [Fact]
    public void A_lambda_key_gets_the_delegates_parameter_types()
    {
        Assert.Contains("hit", Labels("monster(\"g\", { act: (me, arena) => arena.| })"));
    }

    [Fact]
    public void A_lambda_argument_gets_them_too()
    {
        Assert.Contains("hp", Labels("each(m => m.|)"));
    }

    [Fact]
    public void A_hint_wins()
    {
        // Arena is a host type here, so the hint names it.
        string source = "monster(\"g\", { act: (me: Arena, arena) => me. })";
        SmoltLang smolt = Host();
        smolt.AddType<Arena>();
        string[] labels = smolt
            .LanguageServiceFor(source)
            .GetCompletions(1, source.LastIndexOf('.') + 2)
            .Items.Select(i => i.Label)
            .ToArray();

        Assert.Contains("hit", labels);
        Assert.DoesNotContain("hp", labels);
    }

    [Fact]
    public void Extra_parameters_stay_unknown()
    {
        Assert.Empty(Labels("monster(\"g\", { act: (me, arena, extra) => extra.| })"));
    }

    [Fact]
    public void Hover_shows_the_type()
    {
        var (service, line, column) = At("monster(\"g\", { act: (me, arena) => are|na.hit() })");

        HoverInfo? hover = service.GetHover(line, column);

        Assert.NotNull(hover);
        Assert.Contains("Arena", hover.Title + "\n" + hover.Documentation);
    }

    [Fact]
    public void Keys_and_lambdas_work_through_a_description()
    {
        HostDescription description = HostDescription.Parse(Host().DescribeHost());
        LanguageService Described(string source) =>
            new(source, SmoltLang.Analyze(source), null, description.Files());
        string[] LabelsOf(string marked)
        {
            int index = marked.LastIndexOf('|');
            string before = marked[..index];
            return Described(marked.Remove(index, 1))
                .GetCompletions(
                    before.Count(c => c == '\n') + 1,
                    index - (before.LastIndexOf('\n') + 1) + 1
                )
                .Items.Select(i => i.Label)
                .ToArray();
        }

        Assert.Equal(["glyph", "hp", "colour", "act", "speed"], LabelsOf("monster(\"g\", { |})"));
        Assert.Equal(
            ["glyph", "hp", "colour", "act", "speed"],
            LabelsOf("world.monster(\"g\", { |})")
        );
        Assert.Equal(["name", "next"], LabelsOf("Node(\"a\", { next: { |} })"));
        Assert.Contains("hit", LabelsOf("monster(\"g\", { act: (me, arena) => arena.| })"));
        Assert.Contains("hp", LabelsOf("each(m => m.|)"));
        Assert.Empty(Described("person({ name: \"x\" })").GetNameDiagnostics());

        string hovered = "monster(\"g\", { act: (me, arena) => arena.hit() })";
        HoverInfo? hover = Described(hovered)
            .GetHover(1, hovered.IndexOf("arena)", StringComparison.Ordinal) + 2);
        Assert.NotNull(hover);
        Assert.Contains("arena: Arena", hover.Title);

        Diagnostic warning = Assert.Single(
            Described("monster(\"g\", { glyph: \"g\", hp: 1, atack: 2 })").GetNameDiagnostics()
        );
        Assert.True(warning.IsWarning);
        Assert.Equal(
            "MonsterDefinition has no 'atack'. Its keys: glyph, hp, colour, act, speed.",
            warning.Message
        );
    }
}
