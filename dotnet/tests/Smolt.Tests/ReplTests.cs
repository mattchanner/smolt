namespace Smolt.Tests;

/// <summary>The REPL runs each entry as soon as it is complete.</summary>
public class ReplTests
{
    [Theory]
    [InlineData("1 + 2")]
    [InlineData("let x = 1")]
    [InlineData("fun double(n) {\n  return n * 2\n}")]
    [InlineData("print(\"a ${1 + 1} b\")")]
    [InlineData("let x = 1 + )")] // a mistake that more lines can't fix: run it and report it
    [InlineData("let s = \"a\nb\"")]
    [InlineData("")]
    public void Whole_entries_are_complete(string source)
    {
        Assert.True(SmoltLang.IsComplete(source));
    }

    [Theory]
    [InlineData("fun double(n) {")]
    [InlineData("let xs = [1,")]
    [InlineData("print(max(1,")]
    [InlineData("1 +")]
    [InlineData("if (x)")]
    [InlineData("let x =")]
    [InlineData("names.")]
    [InlineData("let s = \"open")]
    [InlineData("print(\"a ${1 +")]
    [InlineData("class Point {\n  init(x) {\n    self.x = x\n  }")]
    public void Entries_left_open_are_not_complete(string source)
    {
        Assert.False(SmoltLang.IsComplete(source));
    }

    private static string Transcript(string typed)
    {
        StringWriter output = new();
        SmoltLang smolt = new(output, output);
        Repl.Run(smolt, new StringReader(typed), output);
        return output.ToString().Replace("\r\n", "\n");
    }

    [Fact]
    public void A_complete_line_runs_at_the_first_enter()
    {
        Assert.Equal("> 3\n> 6\n> ", Transcript("1 + 2\n2 * 3\n"));
    }

    [Fact]
    public void An_open_entry_carries_on_at_the_more_prompt()
    {
        string transcript = Transcript("fun double(n) {\n  return n * 2\n}\ndouble(21)\n");

        Assert.Equal("> ... ... > 42\n> ", transcript);
    }

    [Fact]
    public void An_empty_line_runs_what_has_been_typed()
    {
        string transcript = Transcript("fun broken( {\n\n1 + 1\n");

        Assert.Contains("Expect parameter name", transcript);
        Assert.EndsWith("> 2\n> ", transcript);
    }

    [Fact]
    public void The_end_of_input_runs_what_is_left_and_ends()
    {
        string transcript = Transcript("let x = 1 +");

        Assert.StartsWith("> ... ", transcript);
        Assert.Contains("Expect expression", transcript);
    }

    [Fact]
    public void The_banner_names_the_language_and_how_to_quit()
    {
        Assert.Contains("smolt", Repl.Banner);
        Assert.Contains("(o)  (o)", Repl.Banner);
        Assert.Contains(
            OperatingSystem.IsWindows() ? "Ctrl+Z then Enter to quit" : "Ctrl+D to quit",
            Repl.Banner
        );
    }

    [Fact]
    public void The_banner_ends_on_a_new_line_so_the_prompt_starts_on_its_own()
    {
        Assert.EndsWith("\n", Repl.Banner.ReplaceLineEndings("\n"));
        Assert.EndsWith("\e[0m\n\n", Repl.ColorBanner(trueColor: true));
    }

    [Theory]
    [InlineData(true, "\e[38;2;27;107;98m")]
    [InlineData(false, "\e[38;5;")]
    public void The_colour_banner_draws_the_mascot_and_says_the_same(bool trueColor, string escape)
    {
        string banner = Repl.ColorBanner(trueColor);

        Assert.Contains(escape, banner);
        Assert.Contains("\u2580", banner);
        Assert.Contains("smolt", banner);
        Assert.Contains("a small scripting language", banner);
        Assert.Contains(
            OperatingSystem.IsWindows() ? "Ctrl+Z then Enter to quit" : "Ctrl+D to quit",
            banner
        );
    }
}
