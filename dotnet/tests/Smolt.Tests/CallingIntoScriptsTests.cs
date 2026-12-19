using Smolt.Modules;
using Smolt.Runtime;

namespace Smolt.Tests;

/// <summary>A host reading a script's globals, calling its functions and evaluating expressions.</summary>
public class CallingIntoScriptsTests
{
    public sealed record Order(int Id, double Total);

    private static SmoltLang Loaded(string source)
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.Run(source);
        Assert.False(smolt.HasError || smolt.HasRuntimeError, string.Join("\n", smolt.Diagnostics));
        return smolt;
    }

    [Fact]
    public void Globals_are_read_as_dotnet_values()
    {
        SmoltLang smolt = Loaded(
            """
            let threshold = 100
            let name = "rules"
            let tiers = ["gold", "silver"]
            let rates = { gold: 0.2 }
            let missing = nil
            """
        );

        Assert.Equal(100m, smolt.GetGlobal("threshold"));
        Assert.Equal(100, smolt.GetGlobal<int>("threshold"));
        Assert.Equal("rules", smolt.GetGlobal<string>("name"));
        Assert.Equal(["gold", "silver"], smolt.GetGlobal<IList<object?>>("tiers"));
        Assert.Equal(0.2m, smolt.GetGlobal<IDictionary<string, object?>>("rates")["gold"]);
        Assert.Null(smolt.GetGlobal<string?>("missing"));
        Assert.True(smolt.HasGlobal("tiers"));
        Assert.False(smolt.HasGlobal("nowhere"));
    }

    [Fact]
    public void Reading_a_global_as_the_wrong_type_says_what_it_is()
    {
        SmoltLang smolt = Loaded("let name = \"rules\"\nlet half = 0.5\nfun f() {}");

        Assert.Equal(
            "'name' is a string, not a number.",
            Assert.Throws<InvalidCastException>(() => smolt.GetGlobal<double>("name")).Message
        );
        Assert.Contains(
            "must be a whole number",
            Assert.Throws<InvalidCastException>(() => smolt.GetGlobal<int>("half")).Message
        );
        Assert.Equal(
            "'f' is a function, not a string.",
            Assert.Throws<InvalidCastException>(() => smolt.GetGlobal<string>("f")).Message
        );
        Assert.Equal(
            "The script has no global named 'nope'.",
            Assert.Throws<ScriptException>(() => smolt.GetGlobal("nope")).Message
        );
    }

    [Fact]
    public void A_function_the_script_defined_can_be_called()
    {
        SmoltLang smolt = Loaded(
            """
            let seen = []
            fun discount(order) {
                seen.add(order.id)
                return order.total > 100 ? order.total * 0.1 : 0
            }
            fun greet(name = "you") { return "hello ${name}" }
            """
        );

        Assert.Equal(15.0, smolt.Call("discount", new Order(1, 150)));
        Assert.Equal(0, smolt.Call<int>("discount", new Order(2, 50)));
        Assert.Equal("hello you", smolt.Call<string>("greet"));
        Assert.Equal([1m, 2m], smolt.GetGlobal<IList<object?>>("seen"));
    }

    [Fact]
    public void A_failing_call_throws_with_the_script_line()
    {
        SmoltLang smolt = Loaded(
            """
            fun check(order) {
                if (order.total < 0) throw "a negative total"
                return true
            }
            let limit = 5
            """
        );

        ScriptException error = Assert.Throws<ScriptException>(() =>
            smolt.Call("check", new Order(1, -1))
        );
        Assert.Equal("a negative total", error.Diagnostics.Single().Message);
        Assert.Equal(2, error.Diagnostics.Single().Line);

        Assert.Equal(
            "Expected 1 argument but got 0.",
            Assert.Throws<ScriptException>(() => smolt.Call("check")).Message
        );
        Assert.Equal(
            "'limit' is a number, not a function.",
            Assert.Throws<ScriptException>(() => smolt.Call("limit")).Message
        );
    }

    [Fact]
    public void Expressions_are_evaluated_against_the_globals()
    {
        SmoltLang smolt = Loaded("let rate = 0.2");
        smolt.SetGlobal("order", new Order(3, 200));

        Assert.Equal(true, smolt.Evaluate("order.total > 100"));
        Assert.Equal(40, smolt.Evaluate<int>("order.total * rate"));
        Assert.Equal(3m, smolt.Evaluate("let doubled = rate * 2\nrate + doubled + 2.4"));
        Assert.Null(smolt.Evaluate("let x = 1"));

        ScriptException mistake = Assert.Throws<ScriptException>(() =>
            smolt.Evaluate("order.total >")
        );
        Assert.Equal(DiagnosticKind.Syntax, mistake.Diagnostics[0].Kind);
    }

    [Fact]
    public void A_function_given_to_the_host_can_be_called_back()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        ScriptValue? handler = null;
        smolt.SetGlobal("onSave", (ScriptValue function) => handler = function);
        smolt.SetGlobal("twice", (IScriptContext script, object function, double value) =>
            script.Invoke(function, script.Invoke(function, value))
        );

        smolt.Run(
            """
            onSave((name) => "saved ${name}")
            let result = twice((n) => n * 3, 2)
            """
        );

        Assert.False(smolt.HasRuntimeError, string.Join("\n", smolt.Diagnostics));
        Assert.Equal(18, smolt.GetGlobal<int>("result"));
        Assert.Equal("saved notes", smolt.Call(handler!, "notes"));
    }

    [Fact]
    public void The_host_can_tell_what_a_script_value_holds()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        List<ScriptValue> given = [];
        smolt.SetGlobal("give", (ScriptValue value) => given.Add(value));

        smolt.Run(
            """
            class Goblin { act() { } }
            enum Mood { Calm, Angry }
            fun think() { }
            give(think)
            give((me) => me)
            give(Goblin)
            give(Goblin())
            give(Mood)
            give(Mood.Angry)
            trait Loud { shout() }
            give(Loud)
            """
        );

        Assert.False(smolt.HasRuntimeError, string.Join("\n", smolt.Diagnostics));
        Assert.Equal(
            [
                (true, "function"),
                (true, "function"),
                (true, "class"),
                (false, "instance"),
                (false, "class"),
                (false, "enum"),
                (false, "class"),
            ],
            given.Select(v => (v.IsCallable, v.TypeName))
        );
    }

    [Fact]
    public void A_script_can_only_do_one_thing_at_a_time()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.SetGlobal("reenter", () => smolt.Evaluate("1"));

        smolt.Run("reenter()");

        Assert.Contains("already running a script", smolt.Diagnostics.Single().Message);
    }
}
