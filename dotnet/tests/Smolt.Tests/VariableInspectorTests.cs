namespace Smolt.Tests;

/// <summary>Inspecting a script's global variables after it runs, for the editor's Variables panel.</summary>
public class VariableInspectorTests
{
    private static IReadOnlyList<VariableNode> Inspect(string source)
    {
        SmoltLang smolt = new(TextWriter.Null, TextWriter.Null);
        smolt.Run(source);
        return smolt.InspectGlobals();
    }

    private static string Describe(VariableNode node) =>
        $"{node.Name} = {node.Value} : {node.Type}";

    [Fact]
    public void Lists_the_scripts_variables_in_the_order_they_were_defined()
    {
        IReadOnlyList<VariableNode> globals = Inspect(
            """
            let count = 3;
            let name = "Ada";
            let done = true;
            let nothing;
            """
        );

        Assert.Equal(
            [
                "count = 3 : number",
                "name = \"Ada\" : string",
                "done = true : boolean",
                "nothing = nil : nil",
            ],
            globals.Select(Describe)
        );
    }

    [Fact]
    public void Leaves_out_built_ins_functions_and_classes()
    {
        IReadOnlyList<VariableNode> globals = Inspect("fun f() {} class C {} let x = 1;");

        Assert.Equal(["x"], globals.Select(g => g.Name));
    }

    [Fact]
    public void An_enum_member_shows_with_its_enum_and_the_enum_is_left_out()
    {
        IReadOnlyList<VariableNode> globals = Inspect(
            "enum Status { Pending, Shipped }\nlet s = Status.Shipped\nlet all = Status.values()"
        );

        Assert.Equal(
            ["s = Status.Shipped : Status", "all = [Status.Pending, Status.Shipped] : list (2)"],
            globals.Select(Describe)
        );
    }

    [Fact]
    public void A_redefined_built_in_is_shown()
    {
        Assert.Equal(["str"], Inspect("let str = \"mine\";").Select(g => g.Name));
    }

    [Fact]
    public void Lists_show_their_items()
    {
        VariableNode list = Assert.Single(Inspect("let xs = [1, \"two\", [3]];"));

        Assert.Equal("[1, \"two\", [3]]", list.Value);
        Assert.Equal("list (3)", list.Type);
        Assert.Equal(
            ["[0] = 1 : number", "[1] = \"two\" : string", "[2] = [3] : list (1)"],
            list.Children.Select(Describe)
        );
        Assert.Equal(["[0] = 3 : number"], list.Children[2].Children.Select(Describe));
    }

    [Fact]
    public void Maps_sets_and_instances_show_their_contents()
    {
        IReadOnlyList<VariableNode> globals = Inspect(
            """
            let m = Map([["a", 1]]);
            let s = Set([5]);
            class P { init() { self.x = 1; self.label = "p"; } }
            let p = P();
            """
        );

        Assert.Equal(["\"a\" = 1 : number"], globals[0].Children.Select(Describe));
        Assert.Equal("map (1)", globals[0].Type);
        Assert.Equal(["5 = 5 : number"], globals[1].Children.Select(Describe));
        Assert.Equal("P instance", globals[2].Type);
        Assert.Equal(
            ["x = 1 : number", "label = \"p\" : string"],
            globals[2].Children.Select(Describe)
        );
    }

    [Fact]
    public void Long_values_are_shortened()
    {
        VariableNode big = Assert.Single(
            Inspect("let big = []; for (let i = 0; i < 100000; i++) big.add(i);")
        );

        Assert.True(big.Value.Length <= VariableNode.MaxValueLength + 1, big.Value);
        Assert.EndsWith("…", big.Value);
        Assert.Equal(VariableNode.MaxChildren + 1, big.Children.Count);
        Assert.Equal("…", big.Children[^1].Name);
        Assert.Equal("99900 more", big.Children[^1].Value);
    }

    [Fact]
    public void A_list_that_contains_itself_does_not_loop_forever()
    {
        VariableNode loop = Assert.Single(Inspect("let a = [1]; a.add(a);"));

        Assert.Equal(2, loop.Children.Count);
        Assert.Empty(loop.Children[1].Children);
        Assert.Equal("(shown above)", loop.Children[1].Value);
    }

    [Fact]
    public void Variables_are_inspected_as_they_were_when_a_runtime_error_stopped_the_script()
    {
        IReadOnlyList<VariableNode> globals = Inspect(
            "let i = 0;\nwhile (true) { i++; if (i == 5) print(nil + 1); }"
        );

        Assert.Equal(["i = 5 : number"], globals.Select(Describe));
    }
}
