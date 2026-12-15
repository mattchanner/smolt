using System.Diagnostics;
using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>The Regex module and s.matches.</summary>
public class RegexTests
{
    private static string[] Output(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private static string Error(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.True(result.HasRuntimeError, "expected a runtime error");
        return result.Errors;
    }

    [Fact]
    public void Test_says_whether_the_pattern_matches_anywhere()
    {
        Assert.Equal(
            ["true", "false", "true"],
            Output(
                """
                print(Regex.test("^\\d+$", "123"))
                print(Regex.test("^\\d+$", "12a"))
                print(Regex.test("b", "abc"))
                """
            )
        );
    }

    [Fact]
    public void Find_gives_the_first_match_or_nil()
    {
        Assert.Equal(
            ["<Match \"22\" at 3>", "22", "3", "nil", "object"],
            Output(
                """
                let m = Regex.find("\\d+", "ab 22 and 333")
                print(m)
                print(m.value)
                print(m.index)
                print(Regex.find("\\d", "none"))
                print(type(m))
                """
            )
        );
    }

    [Fact]
    public void Groups_are_numbered_from_one_and_nil_when_unmatched()
    {
        Assert.Equal(
            ["[\"2024\", \"05\", nil]", "2024"],
            Output(
                """
                let m = Regex.find("(\\d{4})-(\\d\\d)(-\\d\\d)?", "on 2024-05")
                print(m.groups)
                let [year, month, day] = m.groups
                print(year)
                """
            )
        );
    }

    [Fact]
    public void Named_groups_are_in_a_map()
    {
        Assert.Equal(
            ["Map {\"user\": \"ada\", \"tag\": nil}", "ada", "[\"ada\", nil]"],
            Output(
                """
                let m = Regex.find("(?<user>\\w+)@\\w+(?<tag>#\\w+)?", "mail ada@home")
                print(m.named)
                print(m.named["user"])
                print(m.groups)
                """
            )
        );
    }

    [Fact]
    public void FindAll_lists_every_match()
    {
        Assert.Equal(
            ["[\"1\", \"22\", \"333\"]", "[1, 3, 6]", "0"],
            Output(
                """
                let all = Regex.findAll("\\d+", "a1b22c333")
                print(all.map((m) => m.value))
                print(all.map((m) => m.index))
                print(Regex.findAll("x", "abc").count)
                """
            )
        );
    }

    [Fact]
    public void Replace_takes_dollar_references()
    {
        Assert.Equal(
            ["home at ada", "a<1>b<2>", "[a1]"],
            Output(
                """
                print(Regex.replace("(\\w+)@(\\w+)", "ada@home", "$2 at $1"))
                print(Regex.replace("(?<n>\\d+)", "a1b2", "<\${n}>"))
                print(Regex.replace("\\w+", "a1", "[$0]"))
                """
            )
        );
    }

    [Fact]
    public void Replace_takes_a_function_of_the_match()
    {
        Assert.Equal(
            ["a2b44c", "A-B"],
            Output(
                """
                print(Regex.replace("\\d+", "a1b22c", (m) => num(m.value) * 2))
                print(Regex.replace("(\\w)", "a-b", (m) => m.groups[0].upper()))
                """
            )
        );
    }

    [Fact]
    public void An_error_in_a_replacement_function_is_the_scripts()
    {
        Assert.Contains("boom", Error("""Regex.replace("a", "aaa", (m) => { throw "boom" })"""));
    }

    [Fact]
    public void A_replacement_must_be_a_string_or_function()
    {
        Assert.Contains(
            "Regex.replace expects a string or a function for replacement.",
            Error("""Regex.replace("a", "a", 1)""")
        );
    }

    [Fact]
    public void Split_cuts_at_each_match()
    {
        Assert.Equal(
            ["[\"a\", \"b\", \"c\"]", "[\"1\", \"+\", \"2\"]"],
            Output(
                """
                print(Regex.split("\\s*,\\s*", "a , b,c"))
                print(Regex.split("(\\+)", "1+2"))
                """
            )
        );
    }

    [Fact]
    public void Escape_makes_text_match_only_itself()
    {
        Assert.Equal(
            ["1\\+1\\?", "true", "false"],
            Output(
                """
                print(Regex.escape("1+1?"))
                print(Regex.test(Regex.escape("1+1"), "is 1+1"))
                print(Regex.test(Regex.escape("1+1"), "is 11"))
                """
            )
        );
    }

    [Fact]
    public void Flags_change_how_the_pattern_matches()
    {
        Assert.Equal(
            ["false", "true", "[\"a\", \"b\"]", "true", "true", "true"],
            Output(
                """
                print(Regex.test("abc", "ABC"))
                print(Regex.test("abc", "ABC", "i"))
                print(Regex.findAll("^\\w", "a\nb", "m").map((m) => m.value))
                print(Regex.test("a.b", "a\nb", "s"))
                print(Regex.test("a b # spaces are ignored", "ab", "x"))
                print(Regex.test("^A.B$", "a\nb", "is"))
                """
            )
        );
    }

    [Fact]
    public void An_unknown_flag_is_an_error()
    {
        Assert.Contains(
            "'g' isn't a regular expression flag. The flags are i, m, s and x.",
            Error("""Regex.test("a", "a", "g")""")
        );
    }

    [Fact]
    public void An_invalid_pattern_says_what_is_wrong()
    {
        string errors = Error("""Regex.test("(ab", "ab")""");

        Assert.Contains(
            "The pattern \"(ab\" isn't a valid regular expression: Not enough )'s (at position 3).",
            errors
        );
    }

    [Fact]
    public void An_invalid_pattern_can_be_caught()
    {
        Assert.Equal(
            ["caught"],
            Output("""try { Regex.find("[", "x") } catch (e) { print("caught") }""")
        );
    }

    [Fact]
    public void A_runaway_match_is_stopped_after_a_second()
    {
        Stopwatch watch = Stopwatch.StartNew();
        string errors = Error($"""Regex.test("(a+)+$", "{new string('a', 40)}b")""");

        Assert.Contains(
            "The pattern \"(a+)+$\" took longer than 1 second to match, so it was stopped.",
            errors
        );
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Strings_have_matches()
    {
        Assert.Equal(
            ["true", "false", "true"],
            Output(
                """
                print("2024-01-31".matches("^\\d{4}-"))
                print("abc".matches("^A"))
                print("abc".matches("^A", "i"))
                """
            )
        );
    }

    [Fact]
    public void Matches_reports_a_bad_pattern()
    {
        Assert.Contains("isn't a valid regular expression", Error("""print("abc".matches(")"))"""));
    }

    [Fact]
    public void Regex_is_safe_for_untrusted_scripts()
    {
        Assert.Contains("Regex", Builtins.Safe);

        StringWriter output = new(),
            errors = new();
        SmoltLang smolt = new(output, errors);
        smolt.UseBuiltins(Builtins.Safe);
        smolt.Run("print(Regex.test(\"a\", \"cat\"))");

        Assert.Empty(smolt.Diagnostics);
        Assert.Equal("true", output.ToString().Trim());
    }

    [Fact]
    public void FindAll_results_complete_list_methods_and_find_results_their_members()
    {
        Assert.Equal(
            Library
                .List.Methods.Select(m => m.Name)
                .Concat(Library.List.Properties.Select(p => p.Name))
                .Order(StringComparer.OrdinalIgnoreCase),
            Members("Regex.findAll(\"a\", \"b\").|")
        );
        Assert.Equal(
            ["groups", "index", "named", "value"],
            Members("let m = Regex.find(\"a\", \"b\")\nm.|").Order()
        );
    }

    private static string[] Members(string marked)
    {
        int index = marked.IndexOf('|');
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        CompletionResult result = LanguageService
            .Create(marked.Remove(index, 1))
            .GetCompletions(line, column);
        Assert.True(result.IsMemberCompletion);
        return result.Items.Select(i => i.Label).ToArray();
    }
}
