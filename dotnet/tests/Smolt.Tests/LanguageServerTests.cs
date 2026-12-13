using System.Text;
using System.Text.Json.Nodes;
using Smolt.LanguageServer;

namespace Smolt.Tests;

/// <summary>The language server's lifecycle, document sync and problems.</summary>
public class LanguageServerTests
{
    private const string Uri = "untitled:Untitled-1";

    internal sealed class Client
    {
        public List<JsonObject> Sent { get; } = [];
        public SmoltLanguageServer Server { get; }

        public Client()
        {
            Server = new SmoltLanguageServer(message =>
            {
                Sent.Add(message);
                return Task.CompletedTask;
            });
        }

        public Task<JsonNode?> Request(string method, JsonNode? parameters = null) =>
            Server.RequestAsync(method, parameters);

        public Task Notify(string method, JsonNode? parameters = null) =>
            Server.NotifyAsync(method, parameters);

        public async Task<Client> Initialized()
        {
            await Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() });
            await Notify("initialized", new JsonObject());
            return this;
        }

        public Task Open(string text, string uri = Uri) =>
            Notify(
                "textDocument/didOpen",
                new JsonObject
                {
                    ["textDocument"] = new JsonObject
                    {
                        ["uri"] = uri,
                        ["languageId"] = "smolt",
                        ["version"] = 1,
                        ["text"] = text,
                    },
                }
            );

        public Task Change(string text, int version, string uri = Uri) =>
            Notify(
                "textDocument/didChange",
                new JsonObject
                {
                    ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = version },
                    ["contentChanges"] = new JsonArray(new JsonObject { ["text"] = text }),
                }
            );

        /// <summary>The messages of the last diagnostics published for a document.</summary>
        public JsonArray LastDiagnostics(string uri = Uri) =>
            Sent.Last(m =>
                m["method"]?.GetValue<string>() == "textDocument/publishDiagnostics"
                && m["params"]!["uri"]!.GetValue<string>() == uri
            )["params"]!["diagnostics"]!.AsArray();
    }

    [Fact]
    public async Task Initialize_answers_with_the_servers_capabilities()
    {
        Client client = new();

        JsonNode? result = await client.Request("initialize", new JsonObject());

        Assert.Equal(1, result!["capabilities"]!["textDocumentSync"]!["change"]!.GetValue<int>());
        Assert.Equal("smolt", result["serverInfo"]!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task Requests_before_initialize_and_after_shutdown_are_errors()
    {
        Client client = new();

        LspException early = await Assert.ThrowsAsync<LspException>(() =>
            client.Request("textDocument/hover", new JsonObject())
        );
        Assert.Equal(LspException.ServerNotInitialized, early.Code);

        await client.Initialized();
        Assert.Null(await client.Request("shutdown"));
        LspException late = await Assert.ThrowsAsync<LspException>(() =>
            client.Request("textDocument/hover", new JsonObject())
        );
        Assert.Equal(LspException.InvalidRequest, late.Code);
    }

    [Fact]
    public async Task An_unknown_method_is_method_not_found()
    {
        Client client = await new Client().Initialized();

        LspException e = await Assert.ThrowsAsync<LspException>(() =>
            client.Request("workspace/unknown", new JsonObject())
        );

        Assert.Equal(LspException.MethodNotFound, e.Code);
    }

    [Fact]
    public async Task Opening_a_document_publishes_its_problems_with_zero_based_ranges()
    {
        Client client = await new Client().Initialized();

        await client.Open("let count = 1\nprint(cuont)");

        JsonNode problem = Assert.Single(client.LastDiagnostics())!;
        Assert.Equal("'cuont' isn't declared anywhere.", problem["message"]!.GetValue<string>());
        Assert.Equal(1, problem["range"]!["start"]!["line"]!.GetValue<int>());
        Assert.Equal(6, problem["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(11, problem["range"]!["end"]!["character"]!.GetValue<int>());
        Assert.Equal(1, problem["severity"]!.GetValue<int>());
    }

    [Fact]
    public async Task Changing_a_document_publishes_its_problems_again()
    {
        Client client = await new Client().Initialized();
        await client.Open("print(cuont)");

        await client.Change("let cuont = 1\nprint(cuont)", version: 2);

        Assert.Empty(client.LastDiagnostics());
        Assert.Equal(2, client.Sent[^1]["params"]!["version"]!.GetValue<int>());
    }

    [Fact]
    public async Task Syntax_errors_are_problems_too()
    {
        Client client = await new Client().Initialized();

        await client.Open("fun f( {");

        Assert.NotEmpty(client.LastDiagnostics());
    }

    [Fact]
    public async Task Closing_a_document_clears_its_problems()
    {
        Client client = await new Client().Initialized();
        await client.Open("print(cuont)");

        await client.Notify(
            "textDocument/didClose",
            new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri } }
        );

        Assert.Empty(client.LastDiagnostics());
    }

    [Fact]
    public async Task An_import_of_an_open_file_sees_its_unsaved_text()
    {
        string folder = Path.Combine(
            Path.GetTempPath(),
            "smolt-lsp-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(folder);
        try
        {
            string lib = Path.Combine(folder, "lib.smolt"),
                main = Path.Combine(folder, "main.smolt");
            File.WriteAllText(lib, "fun old() {}\n");
            Client client = await new Client().Initialized();
            await client.Open("fun fresh() {}\n", new Uri(lib).AbsoluteUri);

            await client.Open("import \"lib\" as lib\nlib.fresh()\n", new Uri(main).AbsoluteUri);

            Assert.Empty(client.LastDiagnostics(new Uri(main).AbsoluteUri));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task An_import_resolves_when_the_uri_escapes_the_drive_colon_as_vs_code_does()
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
            // VS Code sends file:///c%3A/Users/... for C:\Users\...
            string escaped = System.Text.RegularExpressions.Regex.Replace(
                main,
                "^file:///([A-Za-z]):",
                match => "file:///" + match.Groups[1].Value.ToLowerInvariant() + "%3A"
            );
            Client client = await new Client().Initialized();

            await client.Open("import \"lib\" as lib\nlib.helper()\n", escaped);

            Assert.Empty(client.LastDiagnostics(escaped));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task Changing_an_open_import_publishes_the_importers_problems_again()
    {
        await InFolder(async folder =>
        {
            string lib = new Uri(Path.Combine(folder, "lib.smolt")).AbsoluteUri,
                main = new Uri(Path.Combine(folder, "main.smolt")).AbsoluteUri;
            Client client = await new Client().Initialized();
            await client.Open("fun helper() {}\n", lib);
            await client.Open("import \"lib\" as lib\nlib.helper()\n", main);
            Assert.Empty(client.LastDiagnostics(main));

            await client.Change("fun renamed() {}\n", version: 2, lib);

            Assert.Contains(
                "helper",
                Assert.Single(client.LastDiagnostics(main))!["message"]!.GetValue<string>()
            );
        });
    }

    [Fact]
    public async Task Closing_an_open_import_publishes_the_importers_problems_from_the_saved_file()
    {
        await InFolder(async folder =>
        {
            File.WriteAllText(Path.Combine(folder, "lib.smolt"), "fun helper() {}\n");
            string lib = new Uri(Path.Combine(folder, "lib.smolt")).AbsoluteUri,
                main = new Uri(Path.Combine(folder, "main.smolt")).AbsoluteUri;
            Client client = await new Client().Initialized();
            await client.Open("fun unsaved() {}\n", lib);
            await client.Open("import \"lib\" as lib\nlib.helper()\n", main);
            Assert.Single(client.LastDiagnostics(main));

            await client.Notify(
                "textDocument/didClose",
                new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = lib } }
            );

            Assert.Empty(client.LastDiagnostics(main));
        });
    }

    [Fact]
    public async Task A_change_on_disk_publishes_the_problems_of_open_scripts_again()
    {
        await InFolder(async folder =>
        {
            string path = Path.Combine(folder, "lib.smolt"),
                main = new Uri(Path.Combine(folder, "main.smolt")).AbsoluteUri;
            Client client = await new Client().Initialized();
            await client.Open("import \"lib\" as lib\nlib.helper()\n", main);
            Assert.Equal(
                "Can't find 'lib'.",
                Assert.Single(client.LastDiagnostics(main))!["message"]!.GetValue<string>()
            );

            File.WriteAllText(path, "fun helper() {}\n");
            await client.Notify(
                "workspace/didChangeWatchedFiles",
                new JsonObject
                {
                    ["changes"] = new JsonArray(
                        new JsonObject { ["uri"] = new Uri(path).AbsoluteUri, ["type"] = 1 }
                    ),
                }
            );

            Assert.Empty(client.LastDiagnostics(main));
        });
    }

    [Fact]
    public async Task Problems_that_havent_changed_are_not_published_again()
    {
        await InFolder(async folder =>
        {
            string lib = new Uri(Path.Combine(folder, "lib.smolt")).AbsoluteUri,
                main = new Uri(Path.Combine(folder, "main.smolt")).AbsoluteUri;
            Client client = await new Client().Initialized();
            await client.Open("fun helper() {}\n", lib);
            await client.Open("import \"lib\" as lib\nlib.helper()\n", main);
            int before = client.Sent.Count;

            await client.Change("fun helper() {}\nfun more() {}\n", version: 2, lib);

            Assert.Equal(
                lib,
                Assert.Single(client.Sent.Skip(before))["params"]!["uri"]!.GetValue<string>()
            );
        });
    }

    private static async Task InFolder(Func<string, Task> test)
    {
        string folder = Path.Combine(
            Path.GetTempPath(),
            "smolt-lsp-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(folder);
        try
        {
            await test(folder);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // ---- Over streams ----

    private static byte[] Framed(params JsonObject[] messages)
    {
        MemoryStream bytes = new();
        foreach (JsonObject message in messages)
        {
            byte[] body = Encoding.UTF8.GetBytes(message.ToJsonString());
            bytes.Write(
                Encoding.ASCII.GetBytes(
                    $"Content-Length: {body.Length}\r\nContent-Type: application/vscode-jsonrpc; charset=utf-8\r\n\r\n"
                )
            );
            bytes.Write(body);
        }
        return bytes.ToArray();
    }

    private static async Task<List<JsonObject>> Read(byte[] output)
    {
        MessageStream stream = new(new MemoryStream(output), Stream.Null);
        List<JsonObject> messages = [];
        while (await stream.ReadAsync() is { } message)
            messages.Add(message);
        return messages;
    }

    private static JsonObject Request(int id, string method, JsonNode? parameters = null) =>
        new()
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method,
            ["params"] = parameters,
        };

    private static JsonObject Notification(string method, JsonNode? parameters = null) =>
        new()
        {
            ["jsonrpc"] = "2.0",
            ["method"] = method,
            ["params"] = parameters,
        };

    [Fact]
    public async Task A_session_over_streams_answers_each_request_by_id_and_exits_cleanly()
    {
        byte[] input = Framed(
            Request(1, "initialize", new JsonObject()),
            Notification("initialized", new JsonObject()),
            Notification(
                "textDocument/didOpen",
                new JsonObject
                {
                    ["textDocument"] = new JsonObject
                    {
                        ["uri"] = Uri,
                        ["languageId"] = "smolt",
                        ["version"] = 1,
                        ["text"] = "print(nope)",
                    },
                }
            ),
            Request(2, "no/such/method"),
            Request(3, "shutdown"),
            Notification("exit")
        );
        MemoryStream output = new();

        int code = await SmoltLanguageServer.RunAsync(new MemoryStream(input), output);

        Assert.Equal(0, code);
        List<JsonObject> messages = await Read(output.ToArray());
        Assert.Equal(1, messages[0]["id"]!.GetValue<int>());
        Assert.NotNull(messages[0]["result"]!["capabilities"]);
        Assert.Equal("textDocument/publishDiagnostics", messages[1]["method"]!.GetValue<string>());
        Assert.Equal(LspException.MethodNotFound, messages[2]["error"]!["code"]!.GetValue<int>());
        Assert.Equal(3, messages[3]["id"]!.GetValue<int>());
        Assert.Null(messages[3]["result"]);
    }

    [Fact]
    public async Task Exiting_without_shutting_down_or_running_out_of_input_exits_with_1()
    {
        Assert.Equal(
            1,
            await SmoltLanguageServer.RunAsync(
                new MemoryStream(Framed(Notification("exit"))),
                new MemoryStream()
            )
        );
        Assert.Equal(1, await SmoltLanguageServer.RunAsync(new MemoryStream(), new MemoryStream()));
    }

    [Fact]
    public async Task Messages_carry_utf8_bodies_of_the_length_given()
    {
        MemoryStream bytes = new();
        MessageStream stream = new(Stream.Null, bytes);

        await stream.WriteAsync(new JsonObject { ["text"] = "café" });

        string written = Encoding.UTF8.GetString(bytes.ToArray());
        Assert.StartsWith("Content-Length: 16\r\n\r\n", written);
        Assert.Equal("café", (await Read(bytes.ToArray()))[0]["text"]!.GetValue<string>());
    }
}
