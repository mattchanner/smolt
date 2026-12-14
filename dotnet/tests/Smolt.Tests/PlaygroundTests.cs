using System.Text.Json;
using Smolt.Playground;

namespace Smolt.Tests;

/// <summary>
/// What the website's playground answers its page (site/play/worker.js), called here on the
/// desktop as the browser calls it through Smolt.Playground's exports.
/// </summary>
public class PlaygroundTests
{
    private readonly PlaygroundService playground = new();

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void Check_gives_the_problems_an_editor_shows()
    {
        JsonElement result = Parse(
            playground.Check(
                "let x = 1\nprint(undeclared)\nprint(File.read(\"a\"))\nlet m = { count: 1 }"
            )
        );

        string[] problems =
        [
            .. result
                .GetProperty("problems")
                .EnumerateArray()
                .Select(p =>
                    $"{p.GetProperty("line")}:{p.GetProperty("column")}+{p.GetProperty("length")} "
                    + $"{p.GetProperty("severity")} {p.GetProperty("message")}"
                ),
        ];
        Assert.Contains("2:7+10 error 'undeclared' isn't declared anywhere.", problems);
        Assert.Contains("3:7+4 error 'File' isn't available to this script.", problems);
        Assert.Contains(problems, p => p.StartsWith("4:11+5 warning ", StringComparison.Ordinal));

        Assert.Equal(
            "This script can't import other files.",
            Parse(playground.Check("import \"x.smolt\" as x"))
                .GetProperty("problems")[0]
                .GetProperty("message")
                .GetString()
        );
        Assert.Empty(Parse(playground.Check("print(1)")).GetProperty("problems").EnumerateArray());
    }

    [Fact]
    public void Complete_answers_as_the_shop_samples_endpoint()
    {
        JsonElement result = Parse(playground.Complete("let xs = [1]\nxs.ma", 2, 6));

        Assert.Equal(4, result.GetProperty("from").GetInt32());
        JsonElement map = result
            .GetProperty("items")
            .EnumerateArray()
            .Single(i => i.GetProperty("label").GetString() == "map");
        Assert.Equal("Method", map.GetProperty("kind").GetString());
        Assert.Equal("map(f)", map.GetProperty("detail").GetString());
        Assert.Equal("map($0)", map.GetProperty("insertText").GetString());
        Assert.True(map.TryGetProperty("documentation", out _));
        Assert.True(map.TryGetProperty("sortText", out _));

        string[] globals =
        [
            .. Parse(playground.Complete("Fi", 1, 3))
                .GetProperty("items")
                .EnumerateArray()
                .Select(i => i.GetProperty("label").GetString()!),
        ];
        Assert.DoesNotContain("File", globals);
    }

    [Fact]
    public void Hover_and_signature_help_answer_or_give_null()
    {
        const string source = "fun area(width, height) {\n  return width * height\n}\narea(2, ";

        JsonElement hover = Parse(playground.Hover(source, 4, 2));
        Assert.Equal("fun area(width, height)", hover.GetProperty("title").GetString());
        Assert.True(hover.TryGetProperty("documentation", out _));
        Assert.Equal("null", playground.Hover(source, 2, 1));

        JsonElement help = Parse(playground.Signature(source, 4, 9));
        Assert.Equal(0, help.GetProperty("activeSignature").GetInt32());
        Assert.Equal(1, help.GetProperty("activeParameter").GetInt32());
        JsonElement signature = help.GetProperty("signatures")[0];
        Assert.Equal("area(width, height)", signature.GetProperty("label").GetString());
        Assert.Equal("height", signature.GetProperty("parameters")[1].GetString());
        Assert.True(signature.TryGetProperty("documentation", out _));
        Assert.Equal("null", playground.Signature("print(1)", 1, 1));
    }

    [Fact]
    public void Format_lays_out_the_script_unless_it_has_errors()
    {
        Assert.Equal(
            "let x = 1\nif (x) { print(x) }\n",
            Parse(playground.Format("let  x=1\nif(x){print(x)}")).GetProperty("source").GetString()
        );
        Assert.Equal(
            "let = (",
            Parse(playground.Format("let = (")).GetProperty("source").GetString()
        );
    }

    private (JsonElement Result, List<(string Text, bool Error)> Lines) Run(string source)
    {
        List<(string, bool)> lines = [];
        JsonElement result = Parse(
            playground.Run(source, (text, error) => lines.Add((text, error)))
        );
        return (result, lines);
    }

    [Fact]
    public void A_run_hands_on_each_line_as_it_is_printed()
    {
        (JsonElement result, List<(string Text, bool Error)> lines) = Run(
            "print(\"hello\")\nfor (let i in range(2)) print(i)"
        );

        Assert.True(result.GetProperty("ok").GetBoolean());
        Assert.Empty(result.GetProperty("problems").EnumerateArray());
        Assert.Empty(result.GetProperty("stackTrace").EnumerateArray());
        Assert.Equal([("hello", false), ("0", false), ("1", false)], lines);
    }

    [Fact]
    public void A_runtime_error_comes_with_its_stack_trace()
    {
        (JsonElement result, List<(string Text, bool Error)> lines) = Run(
            "fun f(x) {\n  return x / nil\n}\nprint(\"before\")\nf(1)"
        );

        Assert.False(result.GetProperty("ok").GetBoolean());
        JsonElement problem = result.GetProperty("problems").EnumerateArray().Single();
        Assert.Equal(2, problem.GetProperty("line").GetInt32());
        Assert.Equal(12, problem.GetProperty("column").GetInt32());
        Assert.Equal("error", problem.GetProperty("severity").GetString());
        Assert.Equal(
            ["f 2:12", "script 5:4"],
            result
                .GetProperty("stackTrace")
                .EnumerateArray()
                .Select(f =>
                    $"{f.GetProperty("function")} {f.GetProperty("line")}:{f.GetProperty("column")}"
                )
        );
        Assert.Equal(("before", false), lines[0]);
        Assert.All(lines.Skip(1), line => Assert.True(line.Error));
    }

    [Theory]
    [InlineData("let = 1", "Expect variable name.")]
    [InlineData("print(File.read(\"a\"))", "'File' isn't available to this script.")]
    [InlineData("print(input())", "'input' isn't available to this script.")]
    [InlineData("import \"x.smolt\" as x", "This script can't import other files.")]
    [InlineData("while (true) print(\"line\")", "The script wrote more than 1,000,000 characters.")]
    [InlineData("let s = \"x\"\nwhile (true) s = s + s", "The script used more than 256 MB.")]
    public void A_run_that_fails_or_is_refused_is_not_ok(string source, string message)
    {
        (JsonElement result, _) = Run(source);

        Assert.False(result.GetProperty("ok").GetBoolean());
        Assert.Equal(message, result.GetProperty("problems")[0].GetProperty("message").GetString());
    }

    [Fact]
    public void Warnings_dont_make_a_run_fail()
    {
        (JsonElement result, _) = Run("let m = { count: 1 }\nprint(m[\"count\"])");

        Assert.True(result.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Each_run_starts_afresh()
    {
        Run("let x = 1");
        (JsonElement result, _) = Run("print(x)");

        Assert.False(result.GetProperty("ok").GetBoolean());
    }

    private static string SiteFolder()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string folder = Path.Combine(dir.FullName, "site");
            if (File.Exists(Path.Combine(folder, "build.mjs")))
                return folder;
        }

        throw new DirectoryNotFoundException("site");
    }

    /// <summary>The steps of the playground's tour, in build.mjs: its own files, and home page examples.</summary>
    private static IEnumerable<string> TourSteps()
    {
        string build = File.ReadAllText(Path.Combine(SiteFolder(), "build.mjs"));
        int start = build.IndexOf("const tour = [", StringComparison.Ordinal);
        string tour = build[start..build.IndexOf("];", start, StringComparison.Ordinal)];
        return System
            .Text.RegularExpressions.Regex.Matches(tour, "(file|home): \"([^\"]+)\"")
            .Select(m =>
                m.Groups[1].Value == "home"
                    ? Path.Combine("examples", m.Groups[2].Value)
                    : Path.Combine("play", "examples", m.Groups[2].Value)
            );
    }

    /// <summary>The scripts the playground's examples menu offers.</summary>
    public static TheoryData<string> MenuExamples() => new(TourSteps());

    [Fact]
    public void The_tour_has_every_playground_example_and_each_step_exists()
    {
        string site = SiteFolder();
        string[] steps = TourSteps().ToArray();
        Assert.All(steps, step => Assert.True(File.Exists(Path.Combine(site, step)), step));
        Assert.Empty(
            Directory
                .GetFiles(Path.Combine(site, "play", "examples"), "*.smolt")
                .Select(f => Path.Combine("play", "examples", Path.GetFileName(f)))
                .Except(steps)
        );
    }

    [Theory]
    [MemberData(nameof(MenuExamples))]
    public void Every_menu_example_checks_clean_and_runs_in_the_playground(string example)
    {
        string source = File.ReadAllText(Path.Combine(SiteFolder(), example));

        Assert.Empty(Parse(playground.Check(source)).GetProperty("problems").EnumerateArray());
        (JsonElement result, List<(string Text, bool Error)> lines) = Run(source);
        Assert.True(result.GetProperty("ok").GetBoolean(), result.ToString());
        Assert.NotEmpty(lines);
    }
}
