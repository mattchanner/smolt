using System.Text.Json.Nodes;
using Smolt.Ast;
using Smolt.Parser;
using Smolt.Tooling;

namespace Smolt.LanguageServer;

/// <summary>
/// A language server for Smolt: answers LSP requests for the documents an editor has open with
/// the library's <see cref="LanguageService"/>, and publishes their problems as they change.
/// </summary>
public sealed partial class SmoltLanguageServer
{
    private readonly Func<JsonObject, Task> send;
    private readonly Dictionary<string, OpenDocument> documents = [];
    private readonly HostDescriptions hosts;

    // The host descriptions that couldn't be read, with why, so each is reported once.
    private readonly HashSet<string> reportedProblems = [];

    private bool initialized;

    // Whether the client takes completion snippets ("total($0)"); without, a function's completion is its name.
    private bool snippets;
    private bool shuttingDown;

    /// <param name="send">Sends a message to the client: a notification such as publishDiagnostics.</param>
    public SmoltLanguageServer(Func<JsonObject, Task> send)
    {
        this.send = send;
        hosts = new HostDescriptions(ReadFile);
    }

    /// <summary>True once the client has sent exit.</summary>
    public bool Exited { get; private set; }

    /// <summary>Runs a server over a pair of streams, such as standard input and output, until the client exits.</summary>
    /// <returns>0 after shutdown then exit; 1 if the client exits without shutting down or the input ends.</returns>
    public static async Task<int> RunAsync(
        Stream input,
        Stream output,
        CancellationToken cancellationToken = default
    )
    {
        MessageStream stream = new(input, output);
        SmoltLanguageServer server = new(message => stream.WriteAsync(message, cancellationToken));

        while (!server.Exited && await stream.ReadAsync(cancellationToken) is { } message)
        {
            if (message["method"]?.GetValue<string>() is not { } method)
                continue; // a response to something the server asked; it asks nothing

            JsonNode? id = message["id"]?.DeepClone();
            JsonNode? parameters = message["params"];
            if (id == null)
            {
                await server.NotifyAsync(method, parameters);
                continue;
            }

            JsonObject response = new() { ["jsonrpc"] = "2.0", ["id"] = id };
            try
            {
                response["result"] = await server.RequestAsync(method, parameters);
            }
            catch (LspException e)
            {
                response["error"] = new JsonObject { ["code"] = e.Code, ["message"] = e.Message };
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                response["error"] = new JsonObject
                {
                    ["code"] = LspException.RequestFailed,
                    ["message"] = e.Message,
                };
            }

            await stream.WriteAsync(response, cancellationToken);
        }

        return server.Exited && server.shuttingDown ? 0 : 1;
    }

    // ---- Requests and notifications ----

    /// <summary>Answers a request; the result is the response's "result".</summary>
    /// <exception cref="LspException">The request is an error, such as one for a method the server doesn't have.</exception>
    public Task<JsonNode?> RequestAsync(string method, JsonNode? parameters)
    {
        if (method == "initialize")
        {
            initialized = true;
            snippets =
                parameters?["capabilities"]?["textDocument"]?["completion"]?["completionItem"]?[
                    "snippetSupport"
                ]?.GetValue<bool>() == true;
            return Task.FromResult<JsonNode?>(Initialize());
        }

        if (!initialized)
            throw new LspException(
                LspException.ServerNotInitialized,
                "The server hasn't been initialized."
            );
        if (shuttingDown)
            throw new LspException(LspException.InvalidRequest, "The server is shutting down.");

        if (method == "shutdown")
        {
            shuttingDown = true;
            return Task.FromResult<JsonNode?>(null);
        }

        // A file's tests, for an editor's test explorer: open or not, as tests are found in every file.
        if (method == "smolt/tests")
            return Task.FromResult<JsonNode?>(Tests(parameters));

        return Task.FromResult(Answer(method, parameters));
    }

    /// <summary>Acts on a notification, which has no response.</summary>
    public async Task NotifyAsync(string method, JsonNode? parameters)
    {
        switch (method)
        {
            case "exit":
                Exited = true;
                break;
            case "textDocument/didOpen" when initialized:
                await OpenAsync(parameters?["textDocument"]);
                break;
            case "textDocument/didChange" when initialized:
                await ChangeAsync(parameters);
                break;
            case "textDocument/didClose" when initialized:
                await CloseAsync(parameters?["textDocument"]);
                break;
            case "workspace/didChangeWatchedFiles"
                when initialized && ChangesHostDescription(parameters):
                await RefreshAllAsync();
                break;
            case "workspace/didChangeWatchedFiles" when initialized:
                await RefreshImportersAsync(except: null);
                break;
        }
    }

    private static JsonObject Initialize() =>
        new()
        {
            ["capabilities"] = Capabilities(),
            ["serverInfo"] = new JsonObject
            {
                ["name"] = "smolt",
                ["version"] = typeof(SmoltLanguageServer).Assembly.GetName().Version?.ToString(3),
            },
        };

    private static partial JsonObject Capabilities();

    private partial JsonNode? Answer(string method, JsonNode? parameters);

    // ---- Documents ----

    private sealed class OpenDocument(string uri, string text, int version)
    {
        public string Uri { get; } = uri;
        public string? Path { get; } = Lsp.PathOf(uri);
        public string Text { get; set; } = text;
        public int Version { get; set; } = version;

        /// <summary>The tooling for the current text, made when first needed.</summary>
        public LanguageService? Service { get; set; }

        /// <summary>The problems last published, so an unchanged set isn't sent again.</summary>
        public JsonArray? Published { get; set; }

        /// <summary>Why the smolt-host.json for the script couldn't be read, when it couldn't.</summary>
        public string? HostProblem { get; set; }
    }

    private async Task OpenAsync(JsonNode? item)
    {
        string uri = Lsp.Text(item, "uri");
        documents[uri] = new OpenDocument(
            uri,
            Lsp.Text(item, "text"),
            item?["version"]?.GetValue<int>() ?? 0
        );
        await PublishDiagnosticsAsync(documents[uri]);
        await RefreshImportersAsync(except: documents[uri]);
    }

    private async Task ChangeAsync(JsonNode? parameters)
    {
        string uri = Lsp.Text(parameters?["textDocument"], "uri");
        if (!documents.TryGetValue(uri, out OpenDocument? document))
            return;

        // The server asks for the whole text on each change, so the last change holds all of it.
        if (parameters?["contentChanges"] is JsonArray { Count: > 0 } changes)
            document.Text = Lsp.Text(changes[^1], "text");
        document.Version = parameters?["textDocument"]?["version"]?.GetValue<int>()
            ?? document.Version;
        document.Service = null;
        await PublishDiagnosticsAsync(document);
        await RefreshImportersAsync(except: document);
    }

    private async Task CloseAsync(JsonNode? item)
    {
        string uri = Lsp.Text(item, "uri");
        if (documents.Remove(uri))
        {
            await SendAsync(
                "textDocument/publishDiagnostics",
                new JsonObject { ["uri"] = uri, ["diagnostics"] = new JsonArray() }
            );
            await RefreshImportersAsync(except: null);
        }
    }

    private OpenDocument Document(JsonNode? parameters)
    {
        string uri = Lsp.Text(parameters?["textDocument"], "uri");
        return documents.TryGetValue(uri, out OpenDocument? document)
            ? document
            : throw new LspException(LspException.InvalidParams, $"'{uri}' isn't open.");
    }

    // The built-ins and import policy come from the smolt-host.json nearest the script, if any.
    private LanguageService ServiceFor(OpenDocument document)
    {
        if (document.Service != null)
            return document.Service;

        ScriptHost host = hosts.For(document.Path);
        document.HostProblem = host.Problem;
        return document.Service = new LanguageService(
            document.Text,
            SmoltLang.Analyze(document.Text),
            document.Path,
            host.Files
        );
    }

    // Imported files are read from the editor when they are open there, so unsaved changes count.
    private string? ReadFile(string path)
    {
        foreach (OpenDocument document in documents.Values)
        {
            if (
                document.Path != null
                && string.Equals(
                    document.Path,
                    Path.GetFullPath(path),
                    OperatingSystem.IsWindows()
                        ? StringComparison.OrdinalIgnoreCase
                        : StringComparison.Ordinal
                )
            )
                return document.Text;
        }

        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // ---- Tests ----

    /// <summary>
    /// The test functions <c>smolt test</c> would run in a document, open or on disk: each one's
    /// name, and a range from its name to its closing brace. Empty when the file can't be read.
    /// </summary>
    private JsonArray Tests(JsonNode? parameters)
    {
        string uri = Lsp.Text(parameters?["textDocument"], "uri");
        string? text =
            documents.TryGetValue(uri, out OpenDocument? open) ? open.Text
            : Lsp.PathOf(uri) is { } path ? ReadFile(path)
            : null;
        if (text == null)
            return [];

        JsonArray tests = [];
        foreach (FunctionStmt test in TestRunner.Find(SmoltLang.Analyze(text)))
        {
            Token name = test.Name;
            SourceSpan body = test.Span;
            tests.Add(
                new JsonObject
                {
                    ["name"] = name.Lexeme,
                    ["range"] =
                        body.EndLine >= name.Line
                            ? Lsp.Range(name.Line, name.Column, body.EndLine, body.EndColumn + 1)
                            : Lsp.Range(name.Line, name.Column, name.Lexeme.Length),
                }
            );
        }

        return tests;
    }

    // ---- Problems ----

    /// <summary>
    /// Publishes again the problems of open scripts that import anything, when they have
    /// changed: an import's text, open or on disk, decides whether it is found and what it has.
    /// </summary>
    private async Task RefreshImportersAsync(OpenDocument? except)
    {
        foreach (OpenDocument document in documents.Values.ToList())
        {
            if (
                document != except
                && ServiceFor(document).Analysis.Statements.OfType<ImportStmt>().Any()
            )
                await PublishDiagnosticsAsync(document, onlyIfChanged: true);
        }
    }

    /// <summary>
    /// Whether a change on disk is to a host description, which changes the built-ins of every
    /// script below it.
    /// </summary>
    private static bool ChangesHostDescription(JsonNode? parameters) =>
        parameters?["changes"] is JsonArray changes
        && changes.Any(c =>
            c?["uri"]?.GetValue<string>() is { } uri
            && uri.EndsWith("/" + HostDescription.FileName, StringComparison.OrdinalIgnoreCase)
        );

    /// <summary>Makes the tooling of every open script again, and publishes the problems that changed.</summary>
    private async Task RefreshAllAsync()
    {
        foreach (OpenDocument document in documents.Values.ToList())
        {
            document.Service = null;
            await PublishDiagnosticsAsync(document, onlyIfChanged: true);
        }
    }

    private async Task PublishDiagnosticsAsync(OpenDocument document, bool onlyIfChanged = false)
    {
        LanguageService service = ServiceFor(document);
        if (document.HostProblem is { } hostProblem && reportedProblems.Add(hostProblem))
        {
            // Shown once: the scripts are checked with the standard built-ins meanwhile.
            await SendAsync(
                "window/showMessage",
                new JsonObject
                {
                    ["type"] = 2,
                    ["message"] =
                        $"Smolt is using the standard built-ins, as the host description can't be read. {hostProblem}",
                }
            );
        }

        JsonArray diagnostics = [];
        foreach (Diagnostic problem in Problems(service))
        {
            JsonObject shown = new()
            {
                ["range"] = Lsp.Range(problem.Line, problem.Column, Math.Max(problem.Length, 1)),
                ["severity"] = problem.IsWarning ? 2 : 1,
                ["source"] = "smolt",
                ["message"] = problem.Message,
            };
            if (problem.IsUnnecessary)
                shown["tags"] = new JsonArray(1); // DiagnosticTag.Unnecessary: shown faded
            diagnostics.Add(shown);
        }

        if (
            onlyIfChanged
            && document.Published != null
            && JsonNode.DeepEquals(document.Published, diagnostics)
        )
            return;

        document.Published = (JsonArray)diagnostics.DeepClone();
        await SendAsync(
            "textDocument/publishDiagnostics",
            new JsonObject
            {
                ["uri"] = document.Uri,
                ["version"] = document.Version,
                ["diagnostics"] = diagnostics,
            }
        );
    }

    /// <summary>The problems the editor shows for a script: syntax and scope errors, imports and names.</summary>
    private static IEnumerable<Diagnostic> Problems(LanguageService service) =>
        service
            .Analysis.Diagnostics.Concat(service.GetImportDiagnostics())
            .Concat(service.GetNameDiagnostics())
            .Where(d => d.File == null);

    private Task SendAsync(string method, JsonNode parameters) =>
        send(
            new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = method,
                ["params"] = parameters,
            }
        );
}
