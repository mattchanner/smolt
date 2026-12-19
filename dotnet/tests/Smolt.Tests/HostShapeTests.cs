using Smolt.Runtime;

namespace Smolt.Tests;

public class HostShapeTests
{
    [Fact]
    public void Keys_follow_the_constructor_then_properties_required_first()
    {
        HostShape shape = HostShape.Of(typeof(MonsterDefinition))!;

        Assert.Equal(
            [("glyph", true), ("hp", true), ("colour", false), ("act", false), ("speed", false)],
            shape.Keys.Select(k => (k.Name, k.Required))
        );
        Assert.Equal(
            ["string", "number", "string", "function", "number"],
            shape.Keys.Select(k => k.TypeText)
        );
        Assert.Equal("How fast.", shape.Keys[4].Documentation);
    }

    [Fact]
    public void A_callback_shape_has_the_delegates_parameter_types()
    {
        HostShape act = HostShape.Of(typeof(MonsterDefinition))!.Keys[3].Shape!;

        Assert.Equal(2, act.Callback!.Count);
        Assert.Same(NativeModules.TypeOfObject(typeof(Mob)), act.Callback[0]!.Value);
        Assert.Same(NativeModules.TypeOfObject(typeof(Arena)), act.Callback[1]!.Value);
        Assert.Equal(2, HostShape.Of(typeof(ItemUse))!.Callback!.Count);
    }

    [Fact]
    public void Nullable_delegates_and_records_unwrap()
    {
        Assert.NotNull(HostShape.Of(typeof(Func<Mob, object?>)));
        Assert.NotNull(HostShape.Of(typeof(Node))!.Keys[1].Shape);
    }

    [Fact]
    public void A_record_that_contains_itself_has_a_shape()
    {
        Assert.Equal("name", HostShape.Of(typeof(Node))!.Keys[1].Shape!.Keys[0].Name);
    }

    [Fact]
    public void Other_types_have_no_shape()
    {
        Assert.Null(HostShape.Of(typeof(string)));
        Assert.Null(HostShape.Of(typeof(int)));
        Assert.Null(HostShape.Of(typeof(ScriptValue)));
        Assert.Null(HostShape.Of(typeof(IDictionary<string, object?>)));
    }

    public record Mixed(bool On, List<int> Items, Dictionary<string, int> Table);

    [Fact]
    public void Boolean_list_and_map_keys_have_their_type_names()
    {
        Assert.Equal(
            ["boolean", "list", "map"],
            HostShape.Of(typeof(Mixed))!.Keys.Select(k => k.TypeText)
        );
    }

    [Fact]
    public void The_unknown_key_message_lists_the_keys_in_order()
    {
        Assert.Equal(
            "Node has no 'x'. Its keys: name, next.",
            HostShape.Of(typeof(Node))!.UnknownKeyMessage("x")
        );
    }

    [Fact]
    public void Host_methods_carry_their_parameter_shapes()
    {
        NativeType registry = NativeModules.TypeOfObject(typeof(Registry));

        IReadOnlyList<HostShape?> monster = registry.Find("monster")!.Parameters;
        Assert.Equal(2, monster.Count);
        Assert.Null(monster[0]);
        Assert.Equal("MonsterDefinition", monster[1]!.TypeName);
        Assert.All(registry.Find("on")!.Parameters, Assert.Null);
    }

    [Fact]
    public void A_delegate_function_and_a_constructor_carry_them_too()
    {
        Assert.NotNull(NativeModules.FunctionOf("f", (MonsterDefinition d) => 1).Parameters[0]);
        Assert.NotNull(
            NativeModules.FunctionOf("f", (MonsterDefinition d) => 1, "doc").Parameters[0]
        );
        Assert.NotNull(NativeModules.ConstructorOf(typeof(Holder), "Holder")!.Parameters[0]);
    }

    [Fact]
    public void Overloads_that_disagree_give_no_shape()
    {
        NativeType adder = NativeModules.TypeOfObject(typeof(TwoAdds));

        Assert.Equal(new HostShape?[] { null }, adder.Find("add")!.Parameters);
    }
}
