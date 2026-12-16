using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Functions with yield in them, which give generators.</summary>
public class GeneratorTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.Equal("", result.Errors);
        return result.Output;
    }

    private static string Errors(string source) => SmoltRunner.RunOnce(source).Errors;

    private const string Naturals = """
        fun naturals() {
            let n = 1
            while (true) {
                yield n
                n++
            }
        }

        """;

    [Fact]
    public void A_for_loop_takes_values_as_it_goes_so_a_generator_may_never_end()
    {
        string[] output = Run(
            Naturals
                + """
                for (let n in naturals()) {
                    if (n > 3) break
                    print(n)
                }
                """
        );

        Assert.Equal(["1", "2", "3"], output);
    }

    [Fact]
    public void Nothing_in_the_body_runs_until_a_value_is_wanted()
    {
        string[] output = Run(
            """
            fun noisy() {
                print("started")
                yield 1
                print("after 1")
                yield 2
            }
            let g = noisy()
            print("made")
            print(g.next())
            print(g.next())
            print(g.next(), g.done)
            """
        );

        Assert.Equal(["made", "started", "1", "after 1", "2", "nil true"], output);
    }

    [Fact]
    public void Done_reads_ahead_and_next_hands_out_what_it_read()
    {
        string[] output = Run(
            """
            fun two() { yield 1; yield 2 }
            let g = two()
            let seen = []
            while (!g.done) seen += g.next()
            print(seen, g.done)
            """
        );

        Assert.Equal(["[1, 2] true"], output);
    }

    [Fact]
    public void Take_and_toList_collect_values()
    {
        string[] output = Run(
            Naturals
                + """
                let g = naturals()
                print(g.take(3), g.take(2))
                fun three() { yield 1; yield 2; yield 3 }
                print(three().toList(), three().take(10), [...three()], type(three()))
                """
        );

        Assert.Equal(["[1, 2, 3] [4, 5]", "[1, 2, 3] [1, 2, 3] [1, 2, 3] generator"], output);
    }

    [Fact]
    public void Yield_spread_hands_on_each_item_and_recursion_works()
    {
        string[] output = Run(
            """
            fun walk(tree) {
                if (tree == nil) return
                yield ...walk(tree.left)
                yield tree.value
                yield ...walk(tree.right)
            }
            let tree = { value: 2, left: { value: 1 }, right: { value: 3 } }
            fun pairs() { yield ...[1, 2]; yield ...Set([3]) }
            print(walk(tree).toList(), pairs().toList())
            """
        );

        Assert.Equal(["[1, 2, 3] [1, 2, 3]"], output);
    }

    [Fact]
    public void Yield_works_inside_every_kind_of_statement()
    {
        string[] output = Run(
            """
            fun all(x) {
                if (x > 0) yield "if"
                else yield "else"
                for (let i = 0; i < 2; i++) yield "for ${i}"
                for (let [k, v] in [["a", 1]]) yield "${k}${v}"
                match (x) {
                    1 => yield "one"
                    _ => yield "other"
                }
                {
                    let inner = "block"
                    yield inner
                }
                for (let i in range(5)) {
                    if (i == 1) continue
                    if (i == 3) break
                    yield "pass ${i}"
                }
                yield
            }
            print(all(1).toList())
            """
        );

        Assert.Equal(
            [
                "[\"if\", \"for 0\", \"for 1\", \"a1\", \"one\", \"block\", \"pass 0\", \"pass 2\", nil]",
            ],
            output
        );
    }

    [Fact]
    public void Try_catch_and_finally_work_around_yields()
    {
        string[] output = Run(
            """
            fun safe(xs) {
                for (let x in xs) {
                    try {
                        if (x == 0) throw "zero"
                        yield 10 / x
                    } catch (e: string) {
                        yield "caught ${e}"
                    } finally {
                        print("finally ${x}")
                    }
                }
            }
            for (let v in safe([1, 0])) print(v)
            """
        );

        Assert.Equal(["10", "finally 1", "caught zero", "finally 0"], output);
    }

    [Fact]
    public void An_error_in_the_body_reaches_the_caller_and_ends_the_generator()
    {
        string[] output = Run(
            """
            fun bad() {
                yield 1
                assert(false, "broken")
            }
            let g = bad()
            print(g.next())
            try { g.next() } catch (e) { print(e.message, e.stack) }
            print(g.done, g.next())
            """
        );

        Assert.Equal(["1", "Assertion failed: broken [\"bad (line 3)\"]", "true nil"], output);
    }

    [Fact]
    public void Return_ends_a_generator()
    {
        string[] output = Run(
            """
            fun upTo(limit) {
                let n = 0
                while (true) {
                    if (n == limit) return
                    yield n++
                }
            }
            print(upTo(3).toList())
            """
        );

        Assert.Equal(["[0, 1, 2]"], output);
    }

    [Fact]
    public void Iterate_may_be_a_generator_and_lambdas_and_methods_may_yield()
    {
        string[] output = Run(
            """
            class Countdown {
                init(from) { self.from = from }
                iterate() {
                    for (let i = self.from; i > 0; i--) yield i
                }
                evens() { for (let i in range(self.from)) if (i % 2 == 0) yield i; }
            }
            let squares = (xs) => { for (let x in xs) yield x * x; }
            for (let i in Countdown(2)) print(i)
            print(Countdown(5).evens().toList(), squares([1, 2]).toList())
            print([for (let i in Countdown(3)) i * 10])
            """
        );

        Assert.Equal(["2", "1", "[0, 2, 4] [1, 4]", "[30, 20, 10]"], output);
    }

    [Fact]
    public void Each_generator_keeps_its_own_place()
    {
        string[] output = Run(
            Naturals
                + """
                let a = naturals()
                let b = naturals()
                print(a.next(), a.next(), b.next(), a.next())
                """
        );

        Assert.Equal(["1 2 1 3"], output);
    }

    [Fact]
    public void A_generator_may_use_another_while_running()
    {
        string[] output = Run(
            Naturals
                + """
                fun evens(source) { for (let n in source) if (n % 2 == 0) yield n; }
                print(evens(naturals()).take(3))
                """
        );

        Assert.Equal(["[2, 4, 6]"], output);
    }

    [Fact]
    public void A_generator_cant_ask_for_its_own_next_value()
    {
        Assert.Contains(
            "is running already",
            Errors(
                """
                let g = nil
                fun selfish() { yield g.next() }
                g = selfish()
                g.next()
                """
            )
        );
    }

    [Theory]
    [InlineData("yield 1", "Can't yield from top-level code")]
    [InlineData("fun f() { yield 1; return 2 }", "A generator can't return a value")]
    [InlineData("class A { init() { yield 1 } }", "An initializer can't yield.")]
    public void Yield_is_refused_where_it_cant_work(string source, string message) =>
        Assert.Contains(message, Errors(source));

    [Fact]
    public void Endless_recursion_through_generators_is_a_stack_overflow()
    {
        Assert.Contains(
            "Stack overflow.",
            Errors(
                """
                fun deeper(n) { yield ...deeper(n + 1) }
                deeper(0).next()
                """
            )
        );
    }

    [Fact]
    public void A_step_limit_stops_an_endless_toList()
    {
        StringWriter errors = new();
        SmoltLang smolt = new(new StringWriter(), errors) { MaxSteps = 10_000 };

        smolt.Run(Naturals + "naturals().toList()");

        Assert.True(smolt.HasRuntimeError);
    }

    [Fact]
    public void Hints_name_generators_and_are_checked()
    {
        string[] output = Run(
            """
            fun first(g: generator) { return g.next() }
            fun one() { yield 1 }
            print(first(one()))
            try { first([1]) } catch (e) { print(e.message) }
            """
        );

        Assert.Equal(["1", "first(g: generator) was given a list."], output);
    }

    [Fact]
    public void The_debugger_stops_inside_a_generator_and_shows_its_frame()
    {
        List<PauseInfo> pauses = [];
        Debugger debugger = new(pause =>
        {
            pauses.Add(pause);
            return DebugAction.Continue;
        });
        debugger.SetBreakpoints(null, [3]);
        SmoltRunner runner = new();
        runner.Smolt.Debugger = debugger;

        RunResult result = runner.Run(
            """
            fun count() {
                for (let i in [1, 2]) {
                    yield i
                }
            }
            for (let n in count()) print(n)
            """
        );

        Assert.Equal(["1", "2"], result.Output);
        Assert.Equal(2, pauses.Count);
        Assert.Equal(["count", "script"], pauses[0].Frames.Select(f => f.Name));
        Assert.Contains(pauses[1].Frames[0].Locals, v => v.Name == "i" && v.Value == "2");
    }

    [Fact]
    public void The_editor_completes_a_generators_members()
    {
        LanguageService service = LanguageService.Create(
            """
            fun one() { yield 1 }
            let g = one()
            g.
            """.Replace("\r\n", "\n")
        );

        string[] labels = service.GetCompletions(3, 3).Items.Select(i => i.Label).ToArray();
        Assert.Contains("next", labels);
        Assert.Contains("done", labels);
        Assert.Contains("take", labels);
        Assert.Contains("toList", labels);
    }

    [Fact]
    public void The_editor_doesnt_warn_when_a_generator_meets_a_generator_hint()
    {
        LanguageService service = LanguageService.Create(
            """
            fun one() { yield 1 }
            fun use(g: generator) { return g }
            use(one())
            let ok: generator = one()
            """.Replace("\r\n", "\n")
        );

        Assert.Empty(service.GetNameDiagnostics());
    }

    private const string Counted = """
        fun counted() {
            try {
                let n = 0
                while (true) {
                    yield n
                    n++
                }
            } catch (e) {
                print("caught")
            } finally {
                print("cleaned up")
            }
        }

        """;

    [Fact]
    public void A_loop_that_breaks_closes_the_generator_it_made()
    {
        string[] output = Run(
            Counted
                + "for (let n in counted()) {\n    if (n == 2) break\n    print(n)\n}\nprint(\"after\")"
        );

        Assert.Equal(["0", "1", "cleaned up", "after"], output);
    }

    [Fact]
    public void A_return_or_an_error_from_the_loop_closes_it_too()
    {
        string[] output = Run(
            Counted
                + "fun first() {\n    for (let n in counted()) return n\n}\nprint(first())\n"
                + "try {\n    for (let n in counted()) throw \"boom\"\n} catch (e) {\n    print(e)\n}"
        );

        Assert.Equal(["cleaned up", "0", "cleaned up", "boom"], output);
    }

    [Fact]
    public void A_generator_held_in_a_variable_is_left_open_to_go_on_with()
    {
        string[] output = Run(
            Counted
                + "let g = counted()\nfor (let n in g) {\n    if (n == 1) break\n}\nprint(g.next())\ng.close()\nprint(g.done, g.next())"
        );

        Assert.Equal(["2", "cleaned up", "true nil"], output);
    }

    [Fact]
    public void Closing_disposes_what_the_generator_opened_with_using()
    {
        string[] output = Run(
            "class Resource {\n    dispose() {\n        print(\"disposed\")\n    }\n}\n"
                + "fun lines() {\n    using (let r = Resource()) {\n        yield 1\n        yield 2\n    }\n}\n"
                + "for (let x in lines()) {\n    print(x)\n    break\n}"
        );

        Assert.Equal(["1", "disposed"], output);
    }

    [Fact]
    public void Closing_an_outer_generator_closes_the_one_it_spreads()
    {
        string[] output = Run(
            Counted
                + "fun outer() {\n    yield ...counted()\n}\nfor (let n in outer()) break\nprint(\"done\")"
        );

        Assert.Equal(["cleaned up", "done"], output);
    }

    [Fact]
    public void Closing_a_generator_that_never_started_runs_nothing()
    {
        Assert.Equal(["true"], Run(Counted + "let g = counted()\ng.close()\nprint(g.done)"));
    }

    [Fact]
    public void A_finally_that_yields_while_closing_is_an_error()
    {
        Assert.Contains(
            "The generator bad yielded a value while it was being closed",
            Errors(
                "fun bad() {\n    try {\n        yield 1\n    } finally {\n        yield 2\n    }\n}\nfor (let n in bad()) break"
            )
        );
    }
}
