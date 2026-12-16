using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Reading and writing a map's keys with '.', as in user.name.</summary>
public class MapDotKeyTests
{
    private static string[] Output(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private static LanguageService Service(string source) =>
        LanguageService.Create(source.Replace("\r\n", "\n"));

    [Fact]
    public void Dot_reads_a_key_and_a_missing_key_is_nil()
    {
        Assert.Equal(
            ["Ada", "nil", "London"],
            Output(
                """
                let user = { name: "Ada", address: { city: "London" } };
                print(user.name);
                print(user.email);
                print(user.address.city);
                """
            )
        );
    }

    [Fact]
    public void Dot_sets_a_key()
    {
        Assert.Equal(
            ["Map {\"name\": \"Grace\", \"email\": \"g@example.com\"}", "Grace"],
            Output(
                """
                let user = { name: "Ada" };
                user.name = "Grace";
                user.email = "g@example.com";
                print(user);
                print(user["name"]);
                """
            )
        );
    }

    [Fact]
    public void Compound_assignment_and_increments_change_a_key()
    {
        Assert.Equal(
            ["13", "2", "3", "1", "4"],
            Output(
                """
                let stats = { total: 10, hits: 1 };
                stats.total += 3;
                print(stats.total);
                print(++stats.hits);
                print(++stats.hits);
                print(stats.hits-- - 2);
                stats.hits++;
                stats.hits++;
                print(stats.hits);
                """
            )
        );
    }

    [Fact]
    public void Increments_work_on_fields_too()
    {
        Assert.Equal(
            ["1", "3"],
            Output(
                """
                class Counter { init() { self.n = 0; } }
                let c = Counter();
                c.n++;
                print(c.n);
                c.n += 2;
                print(c.n);
                """
            )
        );
    }

    [Fact]
    public void Optional_chaining_reads_keys()
    {
        Assert.Equal(
            ["Ada", "nil", "nil"],
            Output(
                """
                let user = { name: "Ada" };
                let nobody = nil;
                print(user?.name);
                print(nobody?.name);
                print(user?.address?.city);
                """
            )
        );
    }

    [Fact]
    public void A_function_held_by_a_key_can_be_called()
    {
        Assert.Equal(
            ["hi Ada"],
            Output(
                """
                let user = { name: "Ada" };
                user.greet = () => "hi " + user.name;
                print(user.greet());
                """
            )
        );
    }

    [Fact]
    public void Methods_win_over_keys()
    {
        Assert.Equal(
            ["[\"keys\", \"count\"]", "2", "7"],
            Output(
                """
                let m = { keys: 1, count: 7 };
                print(m.keys());
                print(m.count);
                print(m["count"]);
                """
            )
        );
    }

    [Fact]
    public void Setting_a_key_named_like_a_method_with_dot_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce("let m = {}; m.count = 1;");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("'count' is a Map member; set the key with [\"count\"].", result.Errors);
    }

    [Fact]
    public void Dot_on_other_values_still_fails()
    {
        Assert.Contains(
            "Can't set 'x' on a string: only instances and maps have fields.",
            SmoltRunner.RunOnce("let s = \"a\"; s.x = 1;").Errors
        );
        Assert.Contains("List has no 'nope'.", SmoltRunner.RunOnce("print([].nope);").Errors);
    }

    [Fact]
    public void Json_reads_with_dot()
    {
        Assert.Equal(
            ["Ada", "2"],
            Output(
                """
                let data = Json.parse("{\"user\": {\"name\": \"Ada\", \"tags\": [1, 2]}}");
                print(data.user.name);
                print(data.user.tags.count);
                """
            )
        );
    }

    // ---- Tooling ----

    [Fact]
    public void Completion_offers_a_literal_s_keys_then_the_methods()
    {
        LanguageService service = Service(
            """
            let user = { name: "Ada", "age": 36, "two words": 1, keys: 2 };
            user.
            """
        );

        string[] labels = service.GetCompletions(2, 6).Items.Select(i => i.Label).ToArray();

        Assert.Equal(["age", "name"], labels[..2]);
        Assert.Contains("keys", labels);
        Assert.Single(labels, l => l == "keys");
        Assert.DoesNotContain("two words", labels);
        Assert.Equal(
            "key name: string",
            service.GetCompletions(2, 6).Items.First(i => i.Label == "name").Detail
        );
    }

    [Fact]
    public void Completion_follows_nested_maps()
    {
        LanguageService service = Service(
            """
            let config = { server: { host: "localhost", port: 80 } };
            config.server.
            """
        );

        Assert.Equal(
            ["host", "port"],
            service.GetCompletions(2, 15).Items.Take(2).Select(i => i.Label)
        );
    }

    [Fact]
    public void Hover_shows_a_key_s_type()
    {
        LanguageService service = Service(
            """
            let user = { name: "Ada", tags: ["x"] };
            print(user.name);
            print(user.tags);
            print(user.email);
            print(user["name"].upper());
            """
        );

        Assert.Equal("key name: string", service.GetHover(2, 13)?.Title);
        Assert.Equal("key tags: list", service.GetHover(3, 13)?.Title);
        Assert.Equal("key email", service.GetHover(4, 13)?.Title);
        Assert.Equal("upper()", service.GetHover(5, 21)?.Title);
    }

    [Fact]
    public void Go_to_definition_finds_the_key_in_the_literal()
    {
        LanguageService service = Service(
            """
            let user = { name: "Ada" };
            print(user.name);
            """
        );

        Assert.Equal(new SourceLocation(1, 14, 4), service.GetDefinition(2, 13));
    }

    [Fact]
    public void Reading_keys_with_dot_is_not_a_problem()
    {
        LanguageService service = Service(
            """
            let user = { name: "Ada" };
            user.email = "a@example.com";
            user.visits = 0;
            user.visits += 1;
            user.visits++;
            print(user.name + user.email + user?.missing);
            let data = Json.parse("{}");
            print(data.anything.at.all);
            """
        );

        Assert.Empty(service.Analysis.Diagnostics);
        Assert.Empty(service.GetNameDiagnostics());
    }

    [Fact]
    public void Keys_named_like_map_methods_are_warned_about()
    {
        LanguageService service = Service(
            """
            let m = { keys: 1, "count": 2, name: 3 };
            m["values"] = 4;
            m["other"] = 5;
            m.get = 6;
            """
        );

        // A literal's keys are the analysis's own warnings, as a run reports them too.
        Diagnostic[] problems = [.. service.Analysis.Diagnostics, .. service.GetNameDiagnostics()];

        Assert.Equal([(1, 11), (1, 20), (2, 3), (4, 3)], problems.Select(p => (p.Line, p.Column)));
        Assert.Equal(
            "The key \"keys\" is named like a Map member, so m.keys is the member: read the key with m[\"keys\"].",
            problems[0].Message
        );
        Assert.True(problems[0].IsWarning);
        Assert.Equal("'get' is a Map member; set the key with [\"get\"].", problems[3].Message);
        Assert.False(problems[3].IsWarning);
    }

    [Fact]
    public void A_run_reports_a_literals_method_named_key_and_goes_on()
    {
        RunResult result = SmoltRunner.RunOnce("let stock = { count: 3 }\nprint(stock[\"count\"])");

        Assert.Equal(["3"], result.Output);
        Assert.Contains(
            "[line 1] Warning at 'count': The key \"count\" is named like a Map member",
            result.Errors
        );
        Assert.False(result.HasError);
    }

    [Fact]
    public void Setting_a_method_named_key_with_dot_is_fixed_with_an_index()
    {
        LanguageService service = Service("let m = {};\nm.count = 1;");

        Diagnostic problem = Assert.Single(service.GetNameDiagnostics());
        CodeFix fix = Assert.Single(service.GetFixes(problem));

        Assert.Equal("Use [\"count\"]", fix.Title);
        Assert.Equal([new TextEdit(2, 2, 6, "[\"count\"]")], fix.Edits);
    }
}
