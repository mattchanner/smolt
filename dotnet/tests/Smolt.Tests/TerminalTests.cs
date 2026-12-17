namespace Smolt.Tests;

/// <summary>The command line's colours and its REPL line editor.</summary>
public class TerminalTests
{
    private static readonly Styles Dark = new(dark: true, trueColor: true);

    private static string Plain(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text, "\e\\[[0-9;]*[A-Za-z]", "");

    [Fact]
    public void Code_is_coloured_without_changing_its_text()
    {
        string source = "let s = \"a ${b}\" // c";
        string coloured = Dark.Code(source);

        Assert.Equal(source, Plain(coloured));
        Assert.Contains(
            Dark.ColorOf(Smolt.Tooling.HighlightKind.Keyword) + "let" + Styles.Reset,
            coloured
        );
        Assert.Contains("\e[38;2;95;198;180mlet", coloured); // the theme's teal
    }

    [Fact]
    public void A_line_is_coloured_as_part_of_the_entry_before_it()
    {
        // The line is inside a string opened on the line before.
        Assert.Equal(
            Dark.ColorOf(Smolt.Tooling.HighlightKind.String) + "still text\"" + Styles.Reset,
            Dark.Code("still text\"", "let s = \"open\n")
        );
    }

    [Fact]
    public void An_error_shows_its_line_and_marks_the_place()
    {
        string source = "let a = 1\nlet total = a +* 2\n";
        Diagnostic error = new(DiagnosticKind.Syntax, 2, 16, 1, "Expect expression.", " at '*'");

        string[] lines = Plain(Dark.Diagnostic(error, _ => source)).Split('\n');

        Assert.Equal(
            [
                "[line 2] Error at '*': Expect expression.",
                " 2 | let total = a +* 2",
                "   |                ^",
            ],
            lines
        );
    }

    [Fact]
    public void A_runtime_error_says_its_message_then_where()
    {
        Diagnostic error = new(DiagnosticKind.Runtime, 1, 7, 1, "Undefined variable 'x'.");

        string text = Dark.Diagnostic(error, _ => "print(x)");

        Assert.StartsWith(Styles.Bold + Dark.Error + "Undefined variable 'x'.", text);
        Assert.Equal(
            ["Undefined variable 'x'.", "[line 1]", " 1 | print(x)", "   |       ^"],
            Plain(text).Split('\n')
        );
    }

    [Fact]
    public void An_error_without_its_source_is_its_line_alone()
    {
        Diagnostic warning = new(DiagnosticKind.Semantic, 3, 1, 1, "Odd.") { IsWarning = true };

        string text = Dark.Diagnostic(warning, _ => null);

        Assert.Contains(Dark.Warning + "Warning", text);
        Assert.Equal("[line 3] Warning: Odd.", Plain(text));
    }

    [Fact]
    public void Smolt_reports_through_the_format_it_is_given()
    {
        StringWriter errors = new();
        SmoltLang smolt = new(new StringWriter(), errors)
        {
            FormatDiagnostic = d => "formatted: " + d.Message,
        };

        smolt.Run("print(x)");

        Assert.StartsWith("formatted: Undefined variable 'x'.", errors.ToString());
        Assert.Single(smolt.Diagnostics);
    }

    [Fact]
    public void A_shown_value_goes_through_the_format_it_is_given()
    {
        StringWriter output = new();
        SmoltLang smolt = new(output, output)
        {
            ShowExpressionValues = true,
            FormatValue = text => "<" + text + ">",
        };

        smolt.Run("[1, \"a\"]");

        Assert.Equal("<[1, \"a\"]>", output.ToString().Trim());
    }

    [Fact]
    public void The_banner_says_the_version()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+", SmoltLang.Version);
        Assert.Contains("smolt " + SmoltLang.Version, Repl.Banner);
        Assert.Contains(SmoltLang.Version, Repl.ColorBanner(trueColor: true));
    }

    private static ConsoleKeyInfo Key(char c) =>
        new(
            c,
            char.IsLetter(c) ? Enum.Parse<ConsoleKey>(char.ToUpperInvariant(c).ToString()) : 0,
            false,
            false,
            false
        );

    private static ConsoleKeyInfo Key(ConsoleKey key, bool control = false) =>
        new('\0', key, false, false, control);

    private static (LineEditor Editor, StringWriter Screen) Editor(
        IEnumerable<ConsoleKeyInfo> keys,
        int width = 80
    )
    {
        Queue<ConsoleKeyInfo> queue = new(keys);
        StringWriter screen = new();
        return (new LineEditor(queue.Dequeue, () => false, screen, () => width, Dark), screen);
    }

    private static IEnumerable<ConsoleKeyInfo> Typed(string text) => text.Select(Key);

    [Fact]
    public void The_editor_returns_what_was_typed_and_colours_it()
    {
        var (editor, screen) = Editor([.. Typed("let x"), Key(ConsoleKey.Enter)]);

        Assert.Equal("let x", editor.ReadLine("> "));
        Assert.Contains(
            Dark.ColorOf(Smolt.Tooling.HighlightKind.Keyword) + "let" + Styles.Reset + " x",
            screen.ToString()
        );
        Assert.Equal(["let x"], editor.History);
    }

    [Fact]
    public void The_editor_moves_and_deletes()
    {
        var (editor, _) = Editor([
            .. Typed("print(1)"),
            Key(ConsoleKey.LeftArrow),
            Key(ConsoleKey.Backspace),
            .. Typed("42"),
            Key(ConsoleKey.Home),
            Key(ConsoleKey.Delete),
            Key(ConsoleKey.End),
            Key(ConsoleKey.LeftArrow, control: true),
            Key(ConsoleKey.Enter),
        ]);

        Assert.Equal("rint(42)", editor.ReadLine("> "));
    }

    [Fact]
    public void The_editor_steps_through_the_history()
    {
        var (editor, _) = Editor([
            Key(ConsoleKey.UpArrow),
            Key(ConsoleKey.UpArrow),
            Key(ConsoleKey.DownArrow),
            Key(ConsoleKey.Enter),
        ]);
        editor.Remember(["first", "second"]);

        Assert.Equal("second", editor.ReadLine("> "));
        Assert.Equal(["first", "second"], editor.History);
    }

    [Fact]
    public void Ctrl_C_drops_the_line_and_Ctrl_D_ends_the_input()
    {
        var (editor, _) = Editor([
            .. Typed("oops"),
            Key(ConsoleKey.C, control: true),
            Key(ConsoleKey.D, control: true),
        ]);

        Assert.Throws<OperationCanceledException>(() => editor.ReadLine("> "));
        Assert.Null(editor.ReadLine("> "));
    }

    [Fact]
    public void AltGr_types_its_character_rather_than_a_shortcut()
    {
        ConsoleKeyInfo euro = new('€', ConsoleKey.E, false, true, true);
        var (editor, _) = Editor([Key('a'), euro, Key(ConsoleKey.Enter)]);

        Assert.Equal("a€", editor.ReadLine("> "));
    }

    [Fact]
    public void A_line_wider_than_the_terminal_puts_the_cursor_back_on_its_row()
    {
        // "> " and 12 characters is 14 cells: two rows of 10. The cursor ends on the second row,
        // so moving to the start goes up one.
        var (editor, screen) = Editor(
            [.. Typed("abcdefghijkl"), Key(ConsoleKey.Home), Key(ConsoleKey.Enter)],
            width: 10
        );

        Assert.Equal("abcdefghijkl", editor.ReadLine("> "));
        Assert.Contains("\e[1A\r\e[2C", screen.ToString());
    }

    [Fact]
    public void Wide_characters_take_two_cells()
    {
        Assert.Equal(2, LineEditor.Cells("中"));
        Assert.Equal(2, LineEditor.Cells("😀"));
        Assert.Equal(1, LineEditor.Cells("e\u0301"));
    }

    [Fact]
    public void The_REPL_reads_through_a_reader_and_drops_a_cancelled_entry()
    {
        StringWriter output = new();
        SmoltLang smolt = new(output, output);
        Queue<Func<string?>> lines = new([
            () => "fun f() {",
            () => throw new OperationCanceledException(),
            () => "print(1 +",
            () => "1)",
            () => null,
        ]);
        List<string> prompts = [];

        Repl.Run(smolt, (prompt, entry) =>
        {
            prompts.Add(prompt + "|" + entry);
            return lines.Dequeue()();
        });

        Assert.Equal("2", output.ToString().Trim());
        Assert.Equal(
            ["> |", "... |fun f() {\n", "> |", "... |print(1 +\n", "> |"],
            prompts.Select(p => p.ReplaceLineEndings("\n"))
        );
    }

    [Fact]
    public void The_colours_are_the_Smolt_themes()
    {
        string root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "samples")))
            root = Path.GetDirectoryName(root)!;
        string themes = Path.Combine(root, "dotnet", "src", "SmoltEditor", "Assets", "Themes");

        foreach (
            (string file, bool dark) in new[]
            {
                ("smolt-dark.json", true),
                ("smolt-light.json", false),
            }
        )
        {
            using var json = System.Text.Json.JsonDocument.Parse(
                File.ReadAllText(Path.Combine(themes, file)),
                new System.Text.Json.JsonDocumentOptions
                {
                    CommentHandling = System.Text.Json.JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                }
            );
            Dictionary<string, string> colors = new(StringComparer.OrdinalIgnoreCase);
            foreach (var color in json.RootElement.GetProperty("colors").EnumerateObject())
                colors[color.Name] = color.Value.GetString()!;
            foreach (var rule in json.RootElement.GetProperty("tokenColors").EnumerateArray())
            {
                if (rule.GetProperty("settings").TryGetProperty("foreground", out var foreground))
                {
                    foreach (var scope in rule.GetProperty("scope").EnumerateArray())
                        colors[scope.GetString()!] = foreground.GetString()!;
                }
            }

            foreach (var (key, (darkColor, lightColor)) in Styles.Theme)
                Assert.Equal(colors[key], dark ? darkColor : lightColor, ignoreCase: true);
        }
    }

    [Theory]
    [InlineData("15;0", false)]
    [InlineData("0;15", true)]
    [InlineData("0;default;7", true)]
    [InlineData(null, false)]
    public void A_light_background_is_read_from_COLORFGBG(string? value, bool light)
    {
        Assert.Equal(light, Styles.IsLightBackground(value));
    }

    [Fact]
    public void Help_lines_say_what_they_are_and_are_coloured_by_it()
    {
        var lines = Smolt.Runtime.HelpText.DescribeLines(
            Smolt.Runtime.Builtins.All.First(b => b.Name == "Math").Value
        );

        Assert.Equal(
            new Smolt.Runtime.HelpLine("Module Math", Smolt.Runtime.HelpLineKind.Heading),
            lines[0]
        );
        Assert.Contains(
            new Smolt.Runtime.HelpLine("Functions", Smolt.Runtime.HelpLineKind.Heading),
            lines
        );
        Assert.Contains(
            new Smolt.Runtime.HelpLine("    Math.abs(x)", Smolt.Runtime.HelpLineKind.Code),
            lines
        );
        Assert.Contains(lines, l =>
            l.Kind == Smolt.Runtime.HelpLineKind.Text
            && l.Text.StartsWith("        Returns the number")
        );

        Assert.Equal(
            Styles.Bold + Dark.Accent + "Functions" + Styles.Reset,
            Dark.Help(lines.First(l => l.Text == "Functions"))
        );
        Assert.Equal(
            "        " + Dark.Prose + "Odd." + Styles.Reset,
            Dark.Help(new Smolt.Runtime.HelpLine("        Odd.", Smolt.Runtime.HelpLineKind.Text))
        );
    }

    [Fact]
    public void Help_prose_wraps_under_its_indent()
    {
        string text = Dark.Help(
            new Smolt.Runtime.HelpLine(
                "    one two three four five six seven eight",
                Smolt.Runtime.HelpLineKind.Text
            ),
            width: 30
        );

        Assert.Equal(
            ["    one two three four five", "    six seven eight"],
            System.Text.RegularExpressions.Regex.Replace(text, "\e\\[[0-9;]*m", "").Split('\n')
        );
    }

    [Fact]
    public void Help_goes_through_the_format_it_is_given()
    {
        StringWriter output = new();
        SmoltLang smolt = new(output, output) { FormatHelp = l => $"{l.Kind}:{l.Text}" };

        smolt.Run("help(print)");

        Assert.StartsWith("Code:print(...values)", output.ToString());
    }

    [Fact]
    public void A_value_that_fits_is_left_on_its_line()
    {
        Assert.Equal("[1, 2, 3]", ValueLayout.Lay("[1, 2, 3]", 80));
        Assert.Equal(
            "\"a long string that is far too wide\"",
            ValueLayout.Lay("\"a long string that is far too wide\"", 20)
        );
    }

    [Fact]
    public void A_wide_list_fills_lines_under_its_bracket()
    {
        string names = "[\"alpha\", \"beta\", \"gamma\", \"delta\", \"epsilon\", \"zeta\"]";

        Assert.Equal(
            "[\n    \"alpha\", \"beta\", \"gamma\",\n    \"delta\", \"epsilon\", \"zeta\"\n]",
            ValueLayout.Lay(names, 34)
        );
    }

    [Fact]
    public void Commas_in_strings_and_nested_collections_stay_with_their_item()
    {
        string map = "Map {\"a, b\": [1, 2], \"c\": {\"d\": 3}, \"long name here\": 4}";

        Assert.Equal(
            "Map {\n    \"a, b\": [1, 2], \"c\": {\"d\": 3},\n    \"long name here\": 4\n}",
            ValueLayout.Lay(map, 40)
        );
    }

    [Fact]
    public void An_item_too_wide_for_a_line_is_laid_out_on_lines_of_its_own()
    {
        string nested = "[[1111111111, 2222222222, 3333333333], 4]";

        Assert.Equal(
            "[\n    [\n        1111111111, 2222222222,\n        3333333333\n    ],\n    4\n]",
            ValueLayout.Lay(nested, 34)
        );
    }
}
