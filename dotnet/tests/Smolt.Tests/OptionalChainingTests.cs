using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>a?.b: when the value left of "?." is nil, the rest of the chain is skipped and gives nil.</summary>
public class OptionalChainingTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    [Theory]
    [InlineData("nil?.name", "nil")]
    [InlineData("user?.name", "Ada")]
    [InlineData("nobody?.name", "nil")]
    [InlineData("nobody?.name.upper()", "nil")]
    [InlineData("nobody?.greet(missing())", "nil")]
    [InlineData("user?.name.upper()", "ADA")]
    [InlineData("user?.greet(\"hi\")", "hi Ada")]
    [InlineData("data?.[\"items\"]?.[0]", "1")]
    [InlineData("data?.[\"none\"]?.[0]", "nil")]
    [InlineData("nil?.[0]", "nil")]
    [InlineData("data[\"missing\"]?.count", "nil")]
    [InlineData("data[\"missing\"]?.count ?? 0", "0")]
    [InlineData("data[\"items\"]?.count", "3")]
    [InlineData("(nobody?.name).length", "")]
    public void A_nil_skips_the_rest_of_the_chain(string expression, string expected)
    {
        string source = """
            class User {
              init(name) { self.name = name; }
              greet(word) { return "${word} ${self.name}"; }
            }
            let user = User("Ada");
            let nobody = nil;
            let data = { items: [1, 2, 3] };
            fun missing() { throw "arguments of a skipped call are not evaluated"; }
            """;

        if (expected.Length == 0)
        {
            RunResult result = SmoltRunner.RunOnce(source + $"\nprint({expression});");
            Assert.True(
                result.HasRuntimeError,
                "a ?. inside brackets ends its chain at the bracket"
            );
            return;
        }

        Assert.Equal(expected, Run(source + $"\nprint({expression});")[^1]);
    }

    [Fact]
    public void A_value_that_isnt_nil_is_used_as_it_is()
    {
        RunResult result = SmoltRunner.RunOnce("let n = 5; print(n?.nope);");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Number has no 'nope'", result.Errors);
    }

    [Fact]
    public void An_optional_chain_cant_be_assigned_to()
    {
        RunResult result = SmoltRunner.RunOnce("let a = nil; a?.b = 1;");

        Assert.True(result.HasError);
        Assert.Contains("Invalid assignment target", result.Errors);
    }

    [Fact]
    public void The_editor_completes_after_a_question_dot()
    {
        LanguageService service = LanguageService.Create("let s = \"abc\";\ns?.");
        CompletionResult result = service.GetCompletions(2, 4);

        Assert.True(result.IsMemberCompletion);
        Assert.Contains(result.Items, i => i.Label == "upper");
    }

    [Fact]
    public void An_optional_chain_has_the_type_of_its_end()
    {
        LanguageService service = LanguageService.Create(
            "let s = \"abc\";\nlet t = s?.upper();\nt."
        );
        Assert.Contains(service.GetCompletions(3, 3).Items, i => i.Label == "lower");
    }
}
