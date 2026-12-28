using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>
/// Parameters that unpack their argument, "{ name }" as a map literal, digits separated by '_',
/// "\u" escapes, hints for functions, dates in a time zone, and the error for 'not'.
/// </summary>
public class SmallSyntaxTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private static string Error(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.True(result.HasError || result.HasRuntimeError, "no error");
        return result.Errors;
    }

    private static string[] Problems(string source)
    {
        LanguageService service = LanguageService.Create(source);
        return
        [
            .. service
                .Analysis.Diagnostics.Concat(service.GetNameDiagnostics())
                .Select(d => $"{d.Line}:{d.Column}+{d.Length} {d.Message}"),
        ];
    }

    /// <summary>What completes at the "@@".</summary>
    private static string[] Completed(string marked)
    {
        marked = marked.Replace("\r\n", "\n");
        int index = marked.IndexOf("@@", StringComparison.Ordinal);
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        return
        [
            .. LanguageService
                .Create(marked.Remove(index, 2))
                .GetCompletions(line, column)
                .Items.Select(i => i.Label),
        ];
    }

    private static string Edited(string source, IEnumerable<TextEdit> edits)
    {
        List<string> lines = [.. source.Replace("\r\n", "\n").Split('\n')];
        foreach (
            TextEdit edit in edits.OrderByDescending(e => e.Line).ThenByDescending(e => e.Column)
        )
            lines[edit.Line - 1] = lines[edit.Line - 1]
                .Remove(edit.Column - 1, edit.Length)
                .Insert(edit.Column - 1, edit.NewText);
        return string.Join("\n", lines);
    }

    // ---- Parameters that unpack ----

    [Fact]
    public void A_parameter_may_unpack_a_map_or_a_list()
    {
        Assert.Equal(
            ["6", "18", "3", "[2, 12]", "Ada of Leeds", "Bo of Hull"],
            Run(
                """
                fun area({ width, height = 2 }, scale = 1) {
                    return width * height * scale
                }
                print(area({ width: 3 }))
                print(area({ width: 3, height: 3 }, scale: 2))
                let add = ([a, b]) => a + b
                print(add([1, 2]))
                print([[1, 2], [3, 4]].map(([a, b]) => a * b))
                let show = ({ name, address: { city } } = { name: "Ada", address: { city: "Leeds" } }) => {
                    return "${name} of ${city}"
                }
                print(show())
                print(show({ name: "Bo", address: { city: "Hull" } }))
                """
            )
        );
    }

    [Fact]
    public void Methods_setters_and_generators_unpack_too()
    {
        Assert.Equal(
            ["[6, 7]", "[1, 2, 3]", "1"],
            Run(
                """
                class Box {
                    init({ w, h }) {
                        self.w = w
                        self.h = h
                    }
                    grow([x, y]) { return [self.w + x, self.h + y] }
                    set size([w, h]) {
                        self.w = w
                        self.h = h
                    }
                }
                let box = Box({ w: 1, h: 2 })
                box.size = [5, 6]
                print(box.grow([1, 1]))
                fun count([from, to]) {
                    while (from <= to) {
                        yield from
                        from++
                    }
                }
                print([...count([1, 3])])
                // Each call has its own.
                let kept = [1, 2].map(n => (({ v }) => () => v)({ v: n }))
                print(kept[0]())
                """
            )
        );
    }

    [Theory]
    [InlineData("fun f({ a }) { return a }\nf(3)", "Expected a map or an instance to unpack")]
    [InlineData("let f = ([a, b]) => a\nf([1])", "Expected a list of 2 items to unpack")]
    [InlineData("fun f({ a }: list) { return a }\nf({ a: 1 })", "f({ a }: list) was given a map.")]
    [InlineData("data class P([a, b])", "A data class's fields are names")]
    [InlineData("fun f({ a }, a) {}", "already exists")]
    public void Unpacking_reports_what_does_not_fit(string source, string expected) =>
        Assert.Contains(expected, Error(source));

    [Fact]
    public void An_unpacked_parameter_shows_as_written_and_its_names_are_known()
    {
        const string source = """
            fun area({ width, size: { height } }, scale = 1) {
                return width * height * scale
            }
            area({ width: 1, size: { height: 2 } }, 2)
            """;
        Assert.Empty(Problems(source));
        LanguageService service = LanguageService.Create(source);
        Assert.Equal(
            "area({ width, size: { height } }, scale = 1)",
            service.GetSignatureHelp(4, 6)?.Signatures[0].Label
        );
        Assert.Equal(1, service.GetDefinition(2, 12)?.Line);
        Assert.Empty(Problems("let f = ([a, b]) => a + b\nf([1, 2])"));
    }

    // ---- { name } ----

    [Fact]
    public void A_name_alone_in_a_map_is_its_key_and_its_value()
    {
        Assert.Equal(
            ["""Map {"name": "Ada", "age": 36}""", """Map {"age": 1, "name": "Ada"}"""],
            Run(
                """
                let name = "Ada"
                let age = 36
                print({ name, age })
                print({ age: 1, ...{ name }, })
                """
            )
        );
        Assert.Contains("Expect ':' after a map key", Error("let x = 1\nprint({ if (x) x })"));
        Assert.Equal(["1:9+4 'nope' isn't declared anywhere."], Problems("print({ nope })"));
    }

    [Theory]
    [InlineData("let a = 1\nprint({ a, b: a })", 1, 5, "let z = 1\nprint({ a: z, b: z })")]
    [InlineData("let { a } = { a: 1 }\nprint(a)", 2, 7, "let { a: z } = { a: 1 }\nprint(z)")]
    [InlineData(
        "let { a = 2 } = { a: 1 }\nprint(a)",
        2,
        7,
        "let { a: z = 2 } = { a: 1 }\nprint(z)"
    )]
    [InlineData("fun f({ a }) { return a }", 1, 23, "fun f({ a: z }) { return z }")]
    [InlineData("let a = 0\n{ a } = { a: 1 }", 1, 5, "let z = 0\n{ a: z } = { a: 1 }")]
    public void Renaming_a_variable_keeps_the_key(string source, int line, int column, string want)
    {
        RenameResult renamed = LanguageService.Create(source).Rename(line, column, "z");
        Assert.Null(renamed.Error);
        Assert.Equal(
            want,
            Edited(
                source,
                renamed.Locations.Select(l => new TextEdit(
                    l.Line,
                    l.Column,
                    l.Length,
                    l.Prefix + "z"
                ))
            )
        );
    }

    // ---- Numbers and escapes ----

    [Fact]
    public void Digits_may_be_separated()
    {
        Assert.Equal(
            ["1000000 65535 170 10.55 10000000000"],
            Run("print(1_000_000, 0xff_ff, 0b1010_1010, 1_0.5_5, 1e1_0)")
        );
        foreach (string wrong in new[] { "1_", "1__0", "0xf_", "1_.5" })
            Assert.NotEmpty(Error($"print({wrong})"));
    }

    [Fact]
    public void Escapes_name_any_character()
    {
        Assert.Equal(
            ["café 😀 AAda!", "true"],
            Run(
                """
                let name = "Ada"
                print("caf\u00e9 \u{1F600} \u{41}${name}\u0021")
                print("\ud83d\ude00" == "\u{1f600}")
                """
            )
        );
        foreach (
            string wrong in new[] { @"\u12", @"\u{110000}", @"\u{}", @"\u{41", @"\u{d800}", @"\u" }
        )
            Assert.Contains("needs a character's number", Error($"print(\"{wrong}\")"));
    }

    // ---- function(number): string ----

    [Fact]
    public void A_function_hint_is_checked_as_function_when_it_runs()
    {
        Assert.Equal(
            ["<4>", "3", "[11, 12]", "nil"],
            Run(
                """
                fun apply(f: function(number): string, x: number): string {
                    return f(x)
                }
                print(apply(n => "<${n}>", 4))
                let add = (a): function(number): number => b => a + b
                print(add(1)(2))
                let all: list<function(number): number> = [add(1), add(2)]
                print(all.map(f => f(10)))
                let none: function(number, string) | nil = nil
                print(none)
                """
            )
        );
        Assert.Contains(
            "f(g: function(number)) was given a number.",
            Error("fun f(g: function(number)) {}\nf(1)")
        );
    }

    [Theory]
    [InlineData("apply((a, b) => a)", "a function that takes 2 arguments")]
    [InlineData("apply(() => \"x\")", "a function that takes no arguments")]
    [InlineData("apply((a, b, ...c) => a)", "a function that takes at least 2 arguments")]
    [InlineData("apply(n => 1)", "a function that returns a number")]
    [InlineData("apply(named)", "a function that returns a number")]
    [InlineData("apply(3)", "a number")]
    [InlineData("apply(n => \"x\")", null)]
    [InlineData("apply((n, m = 1) => \"x\")", null)]
    [InlineData("apply((...all) => all[0])", null)]
    [InlineData("apply(n => n.name)", null)]
    [InlineData("apply(str)", null)]
    public void The_editor_checks_a_function_against_its_hint(string call, string? given)
    {
        string[] problems = Problems(
            $$"""
            fun apply(f: function(number): string) { return f(1) }
            fun named(x) { return 2 }
            let n = named
            {{call}}
            """
        );
        if (given == null)
            Assert.Empty(problems);
        else
            Assert.EndsWith(
                $"apply(f: function(number): string) is given {given}.",
                Assert.Single(problems)
            );
    }

    [Fact]
    public void Calling_a_hinted_function_is_checked_and_typed()
    {
        Assert.Equal(
            ["2:7+3 f is hinted function(number): string, but is given a string."],
            Problems("fun apply(f: function(number): string) {\n    f(\"x\")\n}")
        );
        Assert.Contains(
            "upper",
            Completed("fun apply(f: function(number): string) {\n    f(1).@@\n}")
        );
        LanguageService service = LanguageService.Create(
            "fun apply(f: function(number, list<string>): string) {\n    f(1, 2)\n}"
        );
        Assert.Equal(
            "f(number, list<string>): string",
            service.GetSignatureHelp(2, 7)?.Signatures[0].Label
        );
    }

    [Theory]
    [InlineData("each(o => o.@@)")]
    [InlineData("each((o) => { o.@@ })")]
    [InlineData("each(f: o => o.@@)")]
    [InlineData("let g: function(Order): number = o => o.@@")]
    public void An_arrow_given_to_a_function_hint_knows_its_parameter(string call) =>
        Assert.Contains(
            "total",
            Completed(
                $$"""
                class Order {
                    total() { return 1 }
                }
                fun each(f: function(Order)) { f(Order()) }
                {{call}}
                """
            )
        );

    // ---- Time zones ----

    [Fact]
    public void Dates_follow_a_zones_clocks()
    {
        Assert.Equal(
            [
                "2026-03-28T09:00:00Z Europe/London nil",
                "2026-03-29T09:00:00+01:00",
                "2026-03-29T10:00:00+01:00 2026-03-29T10:00:00+01:00",
                "2026-07-31T09:00:00+01:00",
                "2026-03-29T02:30:00+01:00 2026-10-25T01:30:00+01:00",
                "2026-03-28T18:00:00+09:00 true",
            ],
            Run(
                """
                let t = Date.of(2026, 3, 28, 9, zone: "Europe/London")
                print(t, t.zone, t.utc().zone)
                print(t.addDays(1))
                print(t.addHours(24), t + 86400)
                print(Date.of(2026, 1, 31, 9, zone: "Europe/London").addMonths(6))
                print(Date.of(2026, 3, 29, 1, 30, zone: "Europe/London"), Date.of(2026, 10, 25, 1, 30, zone: "Europe/London"))
                let there = t.inZone("Asia/Tokyo")
                print(there, there == t)
                """
            )
        );
    }

    [Fact]
    public void Text_is_read_in_a_zone_unless_it_says_its_own()
    {
        Assert.Equal(
            [
                "2026-07-01T09:00:00-04:00",
                "2026-07-01T05:00:00-04:00",
                "2026-07-01T16:00:00+09:00",
                "2026-07-01T09:00:00Z",
            ],
            Run(
                """
                print(Date.parse("2026-07-01 09:00", "America/New_York"))
                print(Date.parse("2026-07-01T09:00:00Z", "America/New_York"))
                print(Date.parse("2026-07-01T09:00:00+02:00", "Asia/Tokyo"))
                print(Date.parse("2026-07-01 09:00"))
                """
            )
        );
        Assert.Contains(
            "There is no time zone \"Mars/Base\".",
            Error("Date.now().inZone(\"Mars/Base\")")
        );
        Assert.Contains("isn't a date", Error("Date.parse(\"soon\", \"Europe/London\")"));
    }

    // ---- not ----

    [Theory]
    [InlineData("if (not ready) print(1)", "if (!ready) print(1)")]
    [InlineData("print(not ready and ready)", "print(!ready and ready)")]
    [InlineData("print(not (ready or false))", "print(!(ready or false))")]
    [InlineData("print(not 1 == 2)", "print(!(1 == 2))")]
    [InlineData("print(1 + 1 not in xs)", "print(!(1 + 1 in xs))")]
    [InlineData("print(xs is not number)", "print(!(xs is number))")]
    public void Not_says_what_to_write_and_can_be_fixed(string line, string want)
    {
        string source = $"let ready = true\nlet xs = [1]\n{line}";
        LanguageService service = LanguageService.Create(source);
        Diagnostic problem = Assert.Single(service.Analysis.Diagnostics);
        Assert.StartsWith("'not' isn't an operator; write", problem.Message);
        string mended = Edited(source, Assert.Single(service.GetFixes(problem)).Edits);
        Assert.EndsWith("\n" + want, mended);
        Assert.Empty(LanguageService.Create(mended).Analysis.Diagnostics);
    }

    [Fact]
    public void Not_can_still_be_a_name()
    {
        Assert.Equal(
            ["false", "2"],
            Run("fun not(x) { return !x }\nprint(not (true))\nlet m = { not: 2 }\nprint(m.not)")
        );
        Assert.Equal(["3"], Run("let not = 3\nprint(not)"));
    }

    // ---- The formatter ----

    [Theory]
    [InlineData("fun f({a,b:c},[d]){}", "fun f({ a, b: c }, [d]) {}\n")]
    [InlineData("print({a,b})", "print({ a, b })\n")]
    [InlineData(
        "let f:list<function(number,string):number> =[]",
        "let f: list<function(number, string): number> = []\n"
    )]
    [InlineData("print(1_000,\"\\u{41}\")", "print(1_000, \"\\u{41}\")\n")]
    [InlineData("print(a<b(c)>d)", null)]
    public void The_formatter_knows_the_new_forms(string source, string? want)
    {
        string formatted = Formatter.Format(source);
        if (want != null)
            Assert.Equal(want.TrimEnd(), formatted.TrimEnd());
        else
            Assert.Contains("a < b(c) > d", formatted);
    }
}
