using System.Text.Json.Nodes;
using Smolt.Tooling;
using Client = Smolt.Tests.LanguageServerTests.Client;

namespace Smolt.Tests;

/// <summary>CompletionItem.SortText and InsertText, and the language server passing them on.</summary>
public class CompletionTextTests
{
    public enum Tier
    {
        Silver = 1,
        Gold = 2,
        Bronze = 3,
    }

    /// <summary>Completions at the last '|' in the text, from a host that added <see cref="Tier"/>.</summary>
    private static IReadOnlyList<CompletionItem> Complete(string marked)
    {
        marked = marked.Replace("\r\n", "\n");
        int index = marked.LastIndexOf('|');
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;

        SmoltLang smolt = new(TextWriter.Null, TextWriter.Null);
        smolt.AddType<Tier>();
        return smolt.LanguageServiceFor(marked.Remove(index, 1)).GetCompletions(line, column).Items;
    }

    private static CompletionItem Item(string marked, string label) =>
        Complete(marked).Single(i => i.Label == label);

    [Fact]
    public void Sort_text_keeps_the_order_completions_are_listed_in()
    {
        IReadOnlyList<CompletionItem> items = Complete("let s = \"a\"\ns.|");

        Assert.Equal(
            items.Select(i => i.Label),
            items.OrderBy(i => i.SortText, StringComparer.Ordinal).Select(i => i.Label)
        );
        Assert.All(items, i => Assert.NotNull(i.SortText));
    }

    [Fact]
    public void A_host_enums_values_come_first_in_order_then_its_methods()
    {
        IReadOnlyList<CompletionItem> items = Complete("Tier.|");

        Assert.Equal(
            ["Silver", "Gold", "Bronze", "parse", "values"],
            items.OrderBy(i => i.SortText, StringComparer.Ordinal).Select(i => i.Label)
        );
    }

    [Fact]
    public void A_script_enums_members_sort_in_declaration_order()
    {
        IReadOnlyList<CompletionItem> items = Complete(
            "enum Size { Small, Large, Medium }\nSize.|"
        );

        Assert.Equal(
            ["Small", "Large", "Medium", "parse", "values"],
            items.OrderBy(i => i.SortText, StringComparer.Ordinal).Select(i => i.Label)
        );
    }

    [Fact]
    public void Functions_and_methods_insert_their_parentheses()
    {
        const string Script = """
            fun total(order) { return 0 }
            fun now() { return 1 }
            class Box { size { return 1 } open(how) { } static make() { } }
            let double = (x) => x * 2
            let b = Box()
            """;

        Assert.Equal("total($0)", Item(Script + "\n|", "total").InsertText);
        Assert.Equal("now()", Item(Script + "\n|", "now").InsertText);
        Assert.Equal("range($0)", Item(Script + "\n|", "range").InsertText);
        Assert.Equal("clock()", Item(Script + "\n|", "clock").InsertText);
        Assert.Equal("open($0)", Item(Script + "\nb.|", "open").InsertText);
        Assert.Equal("make()", Item(Script + "\nBox.|", "make").InsertText);
        Assert.Equal("upper()", Item(Script + "\n\"a\".|", "upper").InsertText);
        Assert.Equal("parse($0)", Item("Tier.|", "parse").InsertText);
    }

    [Fact]
    public void Everything_else_inserts_its_label()
    {
        const string Script = """
            class Box { size { return 1 } }
            let double = (x) => x * 2
            let b = Box()
            """;

        Assert.Null(Item(Script + "\n|", "Box").InsertText);
        Assert.Null(Item(Script + "\n|", "double").InsertText);
        Assert.Null(Item(Script + "\n|", "Math").InsertText);
        Assert.Null(Item(Script + "\n|", "Tier").InsertText);
        Assert.Null(Item(Script + "\n|", "while").InsertText);
        Assert.Null(Item(Script + "\nb.|", "size").InsertText);
        Assert.Null(Item("Tier.|", "Gold").InsertText);
    }

    [Fact]
    public void No_parentheses_before_a_call_or_after_a_pipe()
    {
        const string Script = "fun total(order) { return 0 }\n";

        Assert.Null(Item(Script + "print(tot|(1))", "total").InsertText);
        Assert.Null(Item(Script + "print(tot| (1))", "total").InsertText);
        Assert.Null(Item(Script + "let x = 1 |> tot|", "total").InsertText);
        Assert.Null(Item(Script + "let x = -1 |> Math.a|", "abs").InsertText);
        Assert.Equal("total($0)", Item(Script + "print(tot|)", "total").InsertText);
    }

    private static async Task<JsonNode> LspItem(
        bool snippets,
        string text,
        int line,
        int character,
        string label
    )
    {
        Client client = new();
        JsonObject completion = snippets
            ? new() { ["completionItem"] = new JsonObject { ["snippetSupport"] = true } }
            : [];
        await client.Request(
            "initialize",
            new JsonObject
            {
                ["capabilities"] = new JsonObject
                {
                    ["textDocument"] = new JsonObject { ["completion"] = completion },
                },
            }
        );
        await client.Notify("initialized", new JsonObject());
        await client.Open(text);

        JsonNode? result = await client.Request(
            "textDocument/completion",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = "untitled:Untitled-1" },
                ["position"] = new JsonObject { ["line"] = line, ["character"] = character },
            }
        );
        return result!["items"]!.AsArray().Single(i => i!["label"]!.GetValue<string>() == label)!;
    }

    [Fact]
    public async Task The_language_server_sends_a_snippet_to_a_client_that_takes_them()
    {
        JsonNode item = await LspItem(snippets: true, "fun total(order) { }\ntot", 1, 3, "total");

        Assert.Equal("total($0)", item["textEdit"]!["newText"]!.GetValue<string>());
        Assert.Equal(2, item["insertTextFormat"]!.GetValue<int>());
        Assert.NotNull(item["sortText"]);
    }

    [Fact]
    public async Task The_language_server_sends_the_name_to_a_client_without_snippets()
    {
        JsonNode item = await LspItem(snippets: false, "fun total(order) { }\ntot", 1, 3, "total");

        Assert.Equal("total", item["textEdit"]!["newText"]!.GetValue<string>());
        Assert.Null(item["insertTextFormat"]);
        Assert.NotNull(item["sortText"]);
    }

    [Fact]
    public async Task The_language_server_sorts_an_enums_members_in_order()
    {
        Client client = await new Client().Initialized();
        await client.Open("enum Size { Small, Large, Medium }\nSize.");

        JsonNode? result = await client.Request(
            "textDocument/completion",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = "untitled:Untitled-1" },
                ["position"] = new JsonObject { ["line"] = 1, ["character"] = 5 },
            }
        );

        Assert.Equal(
            ["Small", "Large", "Medium", "parse", "values"],
            result!["items"]!
                .AsArray()
                .OrderBy(i => i!["sortText"]!.GetValue<string>(), StringComparer.Ordinal)
                .Select(i => i!["label"]!.GetValue<string>())
        );
    }
}
