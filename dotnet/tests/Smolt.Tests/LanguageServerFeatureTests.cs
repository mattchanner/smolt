using System.Text.Json.Nodes;
using Smolt.LanguageServer;
using Client = Smolt.Tests.LanguageServerTests.Client;

namespace Smolt.Tests;

/// <summary>The language server's answers: completion, hover, navigation, rename, outline, formatting and fixes.</summary>
public class LanguageServerFeatureTests
{
    private const string Uri = "untitled:Untitled-1";

    private static async Task<Client> Opened(string text)
    {
        Client client = await new Client().Initialized();
        await client.Open(text);
        return client;
    }

    /// <summary>Parameters for a request at a 0-based line and character.</summary>
    private static JsonObject At(int line, int character, JsonObject? more = null)
    {
        JsonObject parameters = new()
        {
            ["textDocument"] = new JsonObject { ["uri"] = Uri },
            ["position"] = new JsonObject { ["line"] = line, ["character"] = character },
        };
        foreach (var (key, value) in more ?? [])
            parameters[key] = value?.DeepClone();
        return parameters;
    }

    private static (int Line, int Character) Start(JsonNode? range) =>
        (range!["start"]!["line"]!.GetValue<int>(), range["start"]!["character"]!.GetValue<int>());

    [Fact]
    public async Task Initialize_lists_each_feature()
    {
        JsonNode? result = await new Client().Request("initialize", new JsonObject());
        JsonNode capabilities = result!["capabilities"]!;

        foreach (
            string provider in new[]
            {
                "completionProvider",
                "hoverProvider",
                "signatureHelpProvider",
                "definitionProvider",
                "referencesProvider",
                "renameProvider",
                "documentSymbolProvider",
                "foldingRangeProvider",
                "documentFormattingProvider",
                "codeActionProvider",
                "inlayHintProvider",
            }
        )
            Assert.NotNull(capabilities[provider]);
    }

    [Fact]
    public async Task Inlay_hints_give_types_and_parameter_names_in_the_range_asked_for()
    {
        Client client = await Opened(
            "fun move(left, top) { return left * top; }\nlet total = move(1, 2);\nmove(3, 4);"
        );

        JsonNode? result = await client.Request(
            "textDocument/inlayHint",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = Uri },
                ["range"] = new JsonObject
                {
                    ["start"] = new JsonObject { ["line"] = 1, ["character"] = 0 },
                    ["end"] = new JsonObject { ["line"] = 1, ["character"] = 23 },
                },
            }
        );

        JsonArray hints = result!.AsArray();
        Assert.Equal(3, hints.Count);
        Assert.Equal(": number", hints[0]!["label"]!.GetValue<string>());
        Assert.Equal(1, hints[0]!["kind"]!.GetValue<int>());
        Assert.Equal(
            (1, 9),
            (
                hints[0]!["position"]!["line"]!.GetValue<int>(),
                hints[0]!["position"]!["character"]!.GetValue<int>()
            )
        );
        Assert.Equal("left:", hints[1]!["label"]!.GetValue<string>());
        Assert.Equal(2, hints[1]!["kind"]!.GetValue<int>());
        Assert.True(hints[1]!["paddingRight"]!.GetValue<bool>());
        Assert.Equal(17, hints[1]!["position"]!["character"]!.GetValue<int>());
    }

    [Fact]
    public async Task Tests_lists_an_open_documents_test_functions_with_their_ranges()
    {
        Client client = await Opened(
            "fun helper() {}\nfun testAdds() {\n    assert(true)\n}\nfun testTakes(x) {}"
        );

        JsonNode? result = await client.Request(
            "smolt/tests",
            new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri } }
        );

        JsonNode test = Assert.Single(result!.AsArray())!;
        Assert.Equal("testAdds", test["name"]!.GetValue<string>());
        Assert.Equal((1, 4), Start(test["range"]));
        Assert.Equal(3, test["range"]!["end"]!["line"]!.GetValue<int>());
    }

    [Fact]
    public async Task Tests_reads_a_file_that_isnt_open_from_disk()
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            "smolt-lsp-" + Guid.NewGuid().ToString("N") + ".smolt"
        );
        File.WriteAllText(path, "fun testOne() {}\nfun testTwo() {}\n");
        try
        {
            Client client = await new Client().Initialized();

            JsonNode? result = await client.Request(
                "smolt/tests",
                new JsonObject
                {
                    ["textDocument"] = new JsonObject
                    {
                        ["uri"] = new System.Uri(path).AbsoluteUri,
                    },
                }
            );

            Assert.Equal(
                ["testOne", "testTwo"],
                result!.AsArray().Select(t => t!["name"]!.GetValue<string>())
            );
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Completion_offers_names_in_scope_replacing_the_word_typed()
    {
        Client client = await Opened("let counter = 1\nprint(cou)");

        JsonNode? result = await client.Request("textDocument/completion", At(1, 9));

        JsonNode item = result!["items"]!
            .AsArray()
            .First(i => i!["label"]!.GetValue<string>() == "counter")!;
        Assert.Equal(6, item["kind"]!.GetValue<int>());
        Assert.Equal((1, 6), Start(item["textEdit"]!["range"]));
        Assert.Equal("counter", item["textEdit"]!["newText"]!.GetValue<string>());
    }

    [Fact]
    public async Task Completion_after_a_dot_offers_members()
    {
        Client client = await Opened("let s = \"abc\"\nprint(s.");

        JsonNode? result = await client.Request("textDocument/completion", At(1, 8));

        Assert.Contains(
            "upper",
            result!["items"]!.AsArray().Select(i => i!["label"]!.GetValue<string>())
        );
    }

    [Fact]
    public async Task Hover_shows_the_declaration_and_its_documentation_as_markdown()
    {
        Client client = await Opened(
            "// Adds two numbers.\nfun add(a, b) { return a + b }\nprint(add(1, 2))"
        );

        JsonNode? result = await client.Request("textDocument/hover", At(2, 7));

        string value = result!["contents"]!["value"]!.GetValue<string>();
        Assert.StartsWith("```smolt\nfun add(a, b)", value);
        Assert.Contains("Adds two numbers.", value);
    }

    [Fact]
    public async Task Hover_finds_a_name_with_the_caret_just_after_it()
    {
        Client client = await Opened("let total = 1\nprint(total)");

        Assert.NotNull(await client.Request("textDocument/hover", At(1, 11)));
    }

    [Fact]
    public async Task Signature_help_shows_the_parameter_being_typed()
    {
        Client client = await Opened("fun add(a, b) { return a + b }\nadd(1, ");

        JsonNode? result = await client.Request("textDocument/signatureHelp", At(1, 7));

        Assert.Equal("add(a, b)", result!["signatures"]![0]!["label"]!.GetValue<string>());
        Assert.Equal(1, result["activeParameter"]!.GetValue<int>());
    }

    [Fact]
    public async Task Definition_and_references_find_the_declaration_and_every_use()
    {
        Client client = await Opened("let total = 1\nprint(total)\ntotal = 2");

        JsonNode? definition = await client.Request("textDocument/definition", At(2, 1));
        JsonNode? references = await client.Request(
            "textDocument/references",
            At(
                0,
                5,
                new JsonObject { ["context"] = new JsonObject { ["includeDeclaration"] = true } }
            )
        );

        Assert.Equal(Uri, definition!["uri"]!.GetValue<string>());
        Assert.Equal((0, 4), Start(definition["range"]));
        Assert.Equal(
            [(0, 4), (1, 6), (2, 0)],
            references!.AsArray().Select(r => Start(r!["range"])).Order()
        );
    }

    [Fact]
    public async Task Definition_in_an_imported_file_gives_that_files_uri()
    {
        string folder = Path.Combine(
            Path.GetTempPath(),
            "smolt-lsp-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "lib.smolt"), "fun helper() {}\n");
            string main = new Uri(Path.Combine(folder, "main.smolt")).AbsoluteUri;
            Client client = await new Client().Initialized();
            await client.Open("import \"lib\" as lib\nlib.helper()\n", main);

            JsonObject parameters = At(1, 5);
            parameters["textDocument"] = new JsonObject { ["uri"] = main };
            JsonNode? definition = await client.Request("textDocument/definition", parameters);

            Assert.EndsWith("/lib.smolt", definition!["uri"]!.GetValue<string>());
            Assert.Equal((0, 4), Start(definition["range"]));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task Rename_changes_every_use_and_prepare_rename_gives_the_names_range()
    {
        Client client = await Opened("let total = 1\nprint(total)");

        JsonNode? prepared = await client.Request("textDocument/prepareRename", At(1, 8));
        JsonNode? edit = await client.Request(
            "textDocument/rename",
            At(1, 8, new JsonObject { ["newName"] = "sum" })
        );

        Assert.Equal((1, 6), Start(prepared!["range"]));
        Assert.Equal("total", prepared["placeholder"]!.GetValue<string>());
        JsonArray changes = edit!["changes"]![Uri]!.AsArray();
        Assert.Equal(2, changes.Count);
        Assert.All(changes, c => Assert.Equal("sum", c!["newText"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Renaming_a_built_in_is_refused_with_the_reason()
    {
        Client client = await Opened("print(clock())");

        LspException e = await Assert.ThrowsAsync<LspException>(() =>
            client.Request("textDocument/prepareRename", At(0, 7))
        );

        Assert.Equal("'clock' is built-in, so it can't be renamed.", e.Message);
    }

    [Fact]
    public async Task Document_symbols_follow_the_outline()
    {
        Client client = await Opened(
            "class Shape {\n    area() { return 0 }\n}\nfun main() {}\nlet count = 1\n"
        );

        JsonArray symbols = (
            await client.Request(
                "textDocument/documentSymbol",
                new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri } }
            )
        )!.AsArray();

        Assert.Equal(
            ["Shape", "main", "count"],
            symbols.Select(s => s!["name"]!.GetValue<string>())
        );
        Assert.Equal(5, symbols[0]!["kind"]!.GetValue<int>());
        Assert.Equal("area", symbols[0]!["children"]![0]!["name"]!.GetValue<string>());
        Assert.Equal(2, symbols[0]!["range"]!["end"]!["line"]!.GetValue<int>());
    }

    [Fact]
    public async Task Document_symbols_list_an_enum_with_its_members()
    {
        Client client = await Opened("enum Status {\n    Pending\n    Shipped = 5\n}\n");

        JsonArray symbols = (
            await client.Request(
                "textDocument/documentSymbol",
                new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri } }
            )
        )!.AsArray();

        JsonNode status = Assert.Single(symbols)!;
        Assert.Equal(
            ("Status", 10),
            (status["name"]!.GetValue<string>(), status["kind"]!.GetValue<int>())
        );
        Assert.Equal(3, status["range"]!["end"]!["line"]!.GetValue<int>());
        JsonArray members = status["children"]!.AsArray();
        Assert.Equal(
            ["Pending = 0", "Shipped = 5"],
            members.Select(m =>
                $"{m!["name"]!.GetValue<string>()} {m["detail"]!.GetValue<string>()}"
            )
        );
        Assert.All(members, m => Assert.Equal(22, m!["kind"]!.GetValue<int>()));
    }

    [Fact]
    public async Task Document_symbols_list_a_setter_beside_its_getter()
    {
        Client client = await Opened(
            "class Circle {\n    area { return 1 }\n    set area(value) { }\n}\n"
        );

        JsonArray symbols = (
            await client.Request(
                "textDocument/documentSymbol",
                new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri } }
            )
        )!.AsArray();

        JsonArray members = symbols[0]!["children"]!.AsArray();
        Assert.Equal(
            ["area getter", "area setter (value)"],
            members.Select(m =>
                $"{m!["name"]!.GetValue<string>()} {m["detail"]!.GetValue<string>()}"
            )
        );
        Assert.Equal((2, 8), Start(members[1]!["selectionRange"]));
    }

    [Fact]
    public async Task Folding_ranges_cover_blocks()
    {
        Client client = await Opened("fun f() {\n    print(1)\n    print(2)\n}\n");

        JsonArray ranges = (
            await client.Request(
                "textDocument/foldingRange",
                new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri } }
            )
        )!.AsArray();

        JsonNode range = Assert.Single(ranges)!;
        Assert.Equal(0, range["startLine"]!.GetValue<int>());
        Assert.Equal(3, range["endLine"]!.GetValue<int>());
    }

    [Fact]
    public async Task Formatting_replaces_the_document_with_the_formatted_text()
    {
        Client client = await Opened("let x=1\nprint(x)");

        JsonArray edits = (
            await client.Request(
                "textDocument/formatting",
                new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri } }
            )
        )!.AsArray();

        JsonNode edit = Assert.Single(edits)!;
        Assert.Equal("let x = 1\nprint(x)\n", edit["newText"]!.GetValue<string>());
        Assert.Equal(1, edit["range"]!["end"]!["line"]!.GetValue<int>());
        Assert.Equal(8, edit["range"]!["end"]!["character"]!.GetValue<int>());
    }

    [Fact]
    public async Task Formatting_a_script_with_syntax_errors_changes_nothing()
    {
        Client client = await Opened("fun f( {");

        JsonArray edits = (
            await client.Request(
                "textDocument/formatting",
                new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri } }
            )
        )!.AsArray();

        Assert.Empty(edits);
    }

    [Fact]
    public async Task Code_actions_offer_the_quick_fixes_for_a_problem()
    {
        Client client = await Opened("let count = 1\nprint(cuont)");
        JsonNode problem = client.LastDiagnostics()[0]!;

        JsonArray actions = (
            await client.Request(
                "textDocument/codeAction",
                new JsonObject
                {
                    ["textDocument"] = new JsonObject { ["uri"] = Uri },
                    ["range"] = problem["range"]!.DeepClone(),
                    ["context"] = new JsonObject
                    {
                        ["diagnostics"] = new JsonArray(problem.DeepClone()),
                    },
                }
            )
        )!.AsArray();

        JsonNode action = actions.First(a =>
            a!["title"]!.GetValue<string>() == "Change to 'count'"
        )!;
        Assert.Equal("quickfix", action["kind"]!.GetValue<string>());
        JsonNode change = action["edit"]!["changes"]![Uri]![0]!;
        Assert.Equal("count", change["newText"]!.GetValue<string>());
        Assert.Equal((1, 6), Start(change["range"]));
    }

    [Fact]
    public async Task A_request_for_a_document_that_isnt_open_is_an_error()
    {
        Client client = await new Client().Initialized();

        LspException e = await Assert.ThrowsAsync<LspException>(() =>
            client.Request("textDocument/hover", At(0, 0))
        );

        Assert.Equal(LspException.InvalidParams, e.Code);
    }
}
