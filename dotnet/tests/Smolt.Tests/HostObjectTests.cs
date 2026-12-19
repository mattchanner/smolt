namespace Smolt.Tests;

/// <summary>A script's maps and instances made into objects of the host's own classes and records.</summary>
public class HostObjectTests
{
    public enum Level
    {
        Low,
        High,
    }

    public sealed record Decision(decimal Percent, string Reason, Level Level = Level.Low);

    public sealed record Line(string Sku, int Quantity);

    public sealed record Invoice(string Number, int TotalPence);

    public sealed record Basket(string Id, IReadOnlyList<Line> Lines, Decision? Decision);

    public sealed class Settings
    {
        public string Name { get; set; } = "";
        public int Retries { get; init; } = 3;
        public required string Region { get; set; }
    }

    public struct Point
    {
        public int X { get; set; }
        public int Y { get; set; }
    }

    public sealed record Checked(int Count)
    {
        public int Count { get; } =
            Count >= 0 ? Count : throw new ArgumentOutOfRangeException(nameof(Count), "below 0");
    }

    public sealed class Pair
    {
        public Pair(string a) => Text = a;

        public Pair(string a, string b, string c) => Text = a + b + c;

        public string Text { get; }
    }

    private static string PairOf(string map) =>
        Run($"fun f() {{ return {map} }}").Call<Pair>("f").Text;

    [Fact]
    public void A_key_only_a_wider_constructor_takes_is_refused()
    {
        InvalidCastException error = Assert.Throws<InvalidCastException>(() =>
            PairOf("{ a: \"1\", b: \"2\" }")
        );
        Assert.Contains("no 'c' was given for Pair.", error.Message);
    }

    [Fact]
    public void Either_constructor_builds_when_its_keys_are_given()
    {
        Assert.Equal("1", PairOf("{ a: \"1\" }"));
        Assert.Equal("123", PairOf("{ a: \"1\", b: \"2\", c: \"3\" }"));
    }

    [Fact]
    public void An_unknown_key_lists_the_keys_of_the_widest_constructor()
    {
        InvalidCastException error = Assert.Throws<InvalidCastException>(() =>
            PairOf("{ a: \"1\", z: \"2\" }")
        );
        Assert.Contains("Pair has no 'z'. Its keys: a, b, c.", error.Message);
    }

    private static string PersonOf(string map) =>
        Run($"fun f() {{ return {map} }}").Call<Person>("f").Name;

    [Fact]
    public void A_key_only_a_narrower_constructor_takes_builds_through_it()
    {
        Assert.Equal("x", PersonOf("{ name: \"x\" }"));
        Assert.Equal("a b", PersonOf("{ first: \"a\", last: \"b\" }"));
    }

    [Fact]
    public void A_key_a_constructor_not_chosen_takes_says_what_was_lacking()
    {
        InvalidCastException error = Assert.Throws<InvalidCastException>(() =>
            PersonOf("{ name: \"x\", first: \"a\" }")
        );
        Assert.Contains("no 'last' was given for Person.", error.Message);
    }

    [Fact]
    public void Keys_of_two_constructors_at_once_are_refused()
    {
        InvalidCastException error = Assert.Throws<InvalidCastException>(() =>
            PersonOf("{ first: \"a\", last: \"b\", name: \"x\" }")
        );
        Assert.Contains(
            "Person has no constructor that takes 'name' with the other keys given.",
            error.Message
        );
    }

    [Fact]
    public void A_key_no_constructor_takes_lists_the_keys()
    {
        InvalidCastException error = Assert.Throws<InvalidCastException>(() =>
            PersonOf("{ nmae: \"x\" }")
        );
        Assert.Contains("Person has no 'nmae'. Its keys: first, last.", error.Message);
    }

    private static SmoltLang Run(string source)
    {
        SmoltLang smolt = new(TextWriter.Null, TextWriter.Null);
        smolt.Run(source);
        Assert.False(smolt.HasError);
        return smolt;
    }

    [Fact]
    public void A_map_a_function_returns_becomes_a_record()
    {
        SmoltLang smolt = Run(
            """
            fun discount(total) {
                return { percent: 10, reason: "big order", level: "High" }
            }
            """
        );

        Decision decision = smolt.Call<Decision>("discount", 500);

        Assert.Equal(new Decision(10, "big order", Level.High), decision);
    }

    [Fact]
    public void A_constructor_parameter_with_a_default_may_be_left_out()
    {
        SmoltLang smolt = Run("let d = { percent: 5, reason: \"x\" }");

        Assert.Equal(Level.Low, smolt.GetGlobal<Decision>("d").Level);
    }

    [Fact]
    public void Keys_match_names_without_regard_to_case()
    {
        SmoltLang smolt = Run("let d = { Percent: 5, REASON: \"x\" }");

        Assert.Equal("x", smolt.GetGlobal<Decision>("d").Reason);
    }

    [Fact]
    public void Records_nest_through_lists_and_properties()
    {
        SmoltLang smolt = Run(
            """
            let b = {
                id: "b1",
                lines: [{ sku: "A", quantity: 2 }, { sku: "B", quantity: 1 }],
                decision: { percent: 1, reason: "r" }
            }
            """
        );

        Basket basket = smolt.GetGlobal<Basket>("b");

        Assert.Equal([new Line("A", 2), new Line("B", 1)], basket.Lines);
        Assert.Equal(1, basket.Decision!.Percent);
    }

    [Fact]
    public void A_nil_value_becomes_null()
    {
        SmoltLang smolt = Run("let b = { id: \"b1\", lines: [], decision: nil }");

        Assert.Null(smolt.GetGlobal<Basket>("b").Decision);
    }

    [Fact]
    public void A_data_class_instance_becomes_a_record()
    {
        SmoltLang smolt = Run(
            """
            data class Result(percent: number, reason: string)
            let r = Result(15, "loyal")
            """
        );

        Assert.Equal(new Decision(15, "loyal"), smolt.GetGlobal<Decision>("r"));
    }

    [Fact]
    public void An_instance_gives_its_public_fields()
    {
        SmoltLang smolt = Run(
            """
            class Answer {
                init() {
                    self.percent = 2
                    self.reason = "r"
                    self._secret = 1
                }
            }
            let a = Answer()
            """
        );

        Assert.Equal(new Decision(2, "r"), smolt.GetGlobal<Decision>("a"));
    }

    [Fact]
    public void Settable_and_init_properties_are_set_from_keys()
    {
        SmoltLang smolt = Run("let s = { name: \"shop\", retries: 5, region: \"eu\" }");

        Settings settings = smolt.GetGlobal<Settings>("s");

        Assert.Equal(("shop", 5, "eu"), (settings.Name, settings.Retries, settings.Region));
    }

    [Fact]
    public void A_property_without_a_key_keeps_its_value()
    {
        SmoltLang smolt = Run("let s = { region: \"eu\" }");

        Assert.Equal(3, smolt.GetGlobal<Settings>("s").Retries);
    }

    [Fact]
    public void A_missing_required_property_is_an_error()
    {
        SmoltLang smolt = Run("let s = { name: \"shop\" }");

        InvalidCastException error = Assert.Throws<InvalidCastException>(() =>
            smolt.GetGlobal<Settings>("s")
        );
        Assert.Equal("'s' isn't a Settings: no 'region' was given for Settings.", error.Message);
    }

    [Fact]
    public void A_key_the_type_has_no_place_for_is_an_error()
    {
        SmoltLang smolt = Run("fun f() { return { percent: 1, reason: \"r\", percnt: 2 } }");

        InvalidCastException error = Assert.Throws<InvalidCastException>(() =>
            smolt.Call<Decision>("f")
        );
        Assert.Equal(
            "What f returned isn't a Decision: Decision has no 'percnt'. Its keys: percent, reason, level.",
            error.Message
        );
    }

    [Fact]
    public void Keys_for_properties_are_not_left_over()
    {
        SmoltLang smolt = Run("let s = { name: \"shop\", retries: 5, region: \"eu\" }");

        Assert.Equal(5, smolt.GetGlobal<Settings>("s").Retries);
    }

    [Fact]
    public void An_instance_may_have_fields_the_type_has_no_place_for()
    {
        SmoltLang smolt = Run(
            """
            class Result {
              init() {
                self.percent = 1
                self.reason = "r"
                self.note = "kept by the script"
              }
            }
            fun f() { return Result() }
            """
        );

        Assert.Equal(1m, smolt.Call<Decision>("f").Percent);
    }

    [Fact]
    public void A_missing_constructor_parameter_is_an_error()
    {
        SmoltLang smolt = Run("fun f() { return { percent: 1 } }");

        InvalidCastException error = Assert.Throws<InvalidCastException>(() =>
            smolt.Call<Decision>("f")
        );
        Assert.Equal(
            "What f returned isn't a Decision: no 'reason' was given for Decision.",
            error.Message
        );
    }

    [Fact]
    public void A_value_of_the_wrong_type_names_its_key()
    {
        SmoltLang smolt = Run("let d = { percent: \"ten\", reason: \"x\" }");

        InvalidCastException error = Assert.Throws<InvalidCastException>(() =>
            smolt.GetGlobal<Decision>("d")
        );
        Assert.Equal("'d' isn't a Decision: d.percent is a string.", error.Message);
    }

    [Fact]
    public void A_constructor_that_refuses_the_values_says_why()
    {
        SmoltLang smolt = Run("let c = { count: -1 }");

        InvalidCastException error = Assert.Throws<InvalidCastException>(() =>
            smolt.GetGlobal<Checked>("c")
        );
        Assert.StartsWith("'c' isn't a Checked: Checked refused c: below 0", error.Message);
    }

    [Fact]
    public void A_struct_with_settable_properties_is_filled_in()
    {
        SmoltLang smolt = Run("let p = { x: 1, y: 2 }");

        Point point = smolt.GetGlobal<Point>("p");

        Assert.Equal((1, 2), (point.X, point.Y));
    }

    [Fact]
    public void A_host_function_takes_a_map_as_its_record_parameter()
    {
        SmoltLang smolt = new(TextWriter.Null, TextWriter.Null);
        Decision? received = null;
        smolt.SetGlobal("apply", (Action<Decision>)(d => received = d));

        smolt.Run("apply({ percent: 3, reason: \"r\" })");

        Assert.False(smolt.HasError);
        Assert.Equal(new Decision(3, "r"), received);
    }

    [Fact]
    public void A_host_function_reports_a_map_missing_a_value()
    {
        StringWriter errors = new();
        SmoltLang smolt = new(TextWriter.Null, errors);
        smolt.SetGlobal("apply", (Action<Decision>)(_ => { }));

        smolt.Run("apply({ percent: 3 })");

        Assert.Contains("no 'reason' was given for Decision.", errors.ToString());
    }

    [Fact]
    public void Key_names_in_errors_are_written_as_scripts_write_them()
    {
        StringWriter errors = new();
        SmoltLang smolt = new(TextWriter.Null, errors);
        smolt.SetGlobal("bill", (Action<Invoice>)(_ => { }));

        smolt.Run("bill({ number: \"7\" })");
        smolt.Run("bill({ number: \"7\", totalPence: \"ten\" })");

        Assert.Contains("no 'totalPence' was given for Invoice.", errors.ToString());
        Assert.Contains("_.totalPence is a string.", errors.ToString());
    }

    [Fact]
    public void A_type_whose_name_starts_with_a_vowel_takes_an()
    {
        StringWriter errors = new();
        SmoltLang smolt = new(TextWriter.Null, errors);
        smolt.SetGlobal("bill", (Action<Invoice>)(_ => { }));

        smolt.Run("bill(3)");

        Assert.Contains("expects an Invoice", errors.ToString());
    }
}
