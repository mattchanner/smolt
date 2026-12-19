using System.Text;
using System.Text.Json.Nodes;
using Smolt.DebugAdapter;
using Smolt.LanguageServer;

namespace Smolt.Tests;

/// <summary>The debug adapter's protocol, launching a script and its output.</summary>
public sealed class DebugAdapterTests : IDisposable
{
    private readonly string folder = Path.Combine(
        Path.GetTempPath(),
        "smolt-dap-" + Guid.NewGuid().ToString("N")
    );

    public DebugAdapterTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, true);

    /// <summary>Talks to an adapter in memory, as VS Code would, keeping everything it sends.</summary>
    internal sealed class Client
    {
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

        private readonly List<JsonObject> sent = [];
        private readonly object gate = new();
        private int sequence;

        public Client()
        {
            Adapter = new SmoltDebugAdapter(message =>
            {
                lock (gate)
                {
                    sent.Add(message);
                    Monitor.PulseAll(gate);
                }
                return Task.CompletedTask;
            });
        }

        public SmoltDebugAdapter Adapter { get; }

        public List<JsonObject> Sent
        {
            get
            {
                lock (gate)
                    return [.. sent];
            }
        }

        public async Task<JsonObject> Request(string command, JsonObject? arguments = null)
        {
            int seq = Interlocked.Increment(ref sequence);
            JsonObject request = new()
            {
                ["seq"] = seq,
                ["type"] = "request",
                ["command"] = command,
            };
            if (arguments != null)
                request["arguments"] = arguments;

            await Adapter.HandleAsync(request);
            return Sent.Single(m =>
                m["type"]?.GetValue<string>() == "response"
                && m["request_seq"]?.GetValue<int>() == seq
            );
        }

        /// <summary>Initializes, launches a script and finishes configuring, as VS Code does before a run.</summary>
        public async Task<Client> Launched(
            string program,
            JsonObject? extra = null,
            Func<Task>? configure = null
        )
        {
            await Request(
                "initialize",
                new JsonObject { ["adapterID"] = "smolt", ["linesStartAt1"] = true }
            );
            JsonObject arguments = new() { ["program"] = program };
            foreach (KeyValuePair<string, JsonNode?> pair in extra ?? [])
                arguments[pair.Key] = pair.Value?.DeepClone();
            JsonObject launch = await Request("launch", arguments);
            Assert.True(launch["success"]!.GetValue<bool>(), launch["message"]?.GetValue<string>());
            if (configure != null)
                await configure();
            await Request("configurationDone");
            return this;
        }

        /// <summary>The events sent so far with this name.</summary>
        public List<JsonObject> Events(string name) =>
            Sent.Where(m =>
                    m["type"]?.GetValue<string>() == "event"
                    && m["event"]?.GetValue<string>() == name
                )
                .ToList();

        /// <summary>Waits for the <paramref name="count"/>th event with this name.</summary>
        public JsonObject WaitFor(string name, int count = 1)
        {
            DateTime deadline = DateTime.UtcNow + Patience;
            lock (gate)
            {
                while (true)
                {
                    List<JsonObject> events = sent.Where(m =>
                            m["type"]?.GetValue<string>() == "event"
                            && m["event"]?.GetValue<string>() == name
                        )
                        .ToList();
                    if (events.Count >= count)
                        return events[count - 1];

                    TimeSpan left = deadline - DateTime.UtcNow;
                    if (left <= TimeSpan.Zero)
                        throw new TimeoutException(
                            $"No '{name}' event #{count}. Sent: {string.Join(", ", sent.Select(m => m["event"] ?? m["command"]))}"
                        );
                    Monitor.Wait(gate, left);
                }
            }
        }

        /// <summary>What the script wrote to the category, once it has ended.</summary>
        public string Output(string category = "stdout")
        {
            WaitFor("terminated");
            return string.Concat(
                Events("output")
                    .Where(e => e["body"]!["category"]!.GetValue<string>() == category)
                    .Select(e => e["body"]!["output"]!.GetValue<string>())
            );
        }

        public int ExitCode() => WaitFor("exited")["body"]!["exitCode"]!.GetValue<int>();
    }

    private string Script(string name, string source)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, source);
        return path;
    }

    [Fact]
    public async Task Initialize_answers_with_the_capabilities_then_says_initialized()
    {
        Client client = new();

        JsonObject response = await client.Request(
            "initialize",
            new JsonObject { ["adapterID"] = "smolt" }
        );

        Assert.True(response["success"]!.GetValue<bool>());
        Assert.True(response["body"]!["supportsConfigurationDoneRequest"]!.GetValue<bool>());
        int initialized = client.Sent.FindIndex(m =>
            m["event"]?.GetValue<string>() == "initialized"
        );
        Assert.True(initialized > client.Sent.IndexOf(response));
    }

    [Fact]
    public async Task A_launched_script_runs_once_configuration_is_done_and_its_output_goes_to_the_client()
    {
        string program = Script("hello.smolt", "print(\"hello\")\nprint(1 + 2)\n");
        Client client = new();
        await client.Request("initialize");
        await client.Request("launch", new JsonObject { ["program"] = program });

        Assert.Empty(client.Events("output"));

        await client.Request("configurationDone");

        Assert.Equal("hello\n3\n", client.Output());
        Assert.Equal(0, client.ExitCode());
        Assert.True(
            client.Sent.IndexOf(client.WaitFor("exited"))
                < client.Sent.IndexOf(client.WaitFor("terminated"))
        );
    }

    [Fact]
    public async Task A_launched_script_and_its_tests_may_send_any_request()
    {
        using WebServer server = WebServer.Start(app =>
            Microsoft.AspNetCore.Builder.EndpointRouteBuilderExtensions.Map(
                app,
                "/echo",
                (Microsoft.AspNetCore.Http.HttpContext context) => context.Request.Method
            )
        );
        string program = Script(
            "web.smolt",
            $"fun sent() {{ return Http.put(\"{server.Url}/echo\").text }}\n"
                + "fun testSends() { assert(sent() == \"PUT\") }\n"
                + "print(sent())\n"
        );

        Client run = await new Client().Launched(program);
        Client tests = await new Client().Launched(
            program,
            new JsonObject { ["tests"] = new JsonArray() }
        );

        Assert.Equal("PUT\n", run.Output());
        Assert.Equal(0, tests.ExitCode());
        Assert.Contains(tests.Events("smoltTest"), e =>
            $"{e["body"]!["test"]} {e["body"]!["state"]}" == "testSends passed"
        );
    }

    [Fact]
    public async Task The_script_reads_its_arguments_and_imports_from_its_own_folder()
    {
        Script("lib.smolt", "fun greet(name) { return \"hi \" + name }\n");
        string program = Script(
            "main.smolt",
            "import \"lib\" as lib\nprint(lib.greet(Env.args[0]))\n"
        );

        Client client = await new Client().Launched(
            program,
            new JsonObject { ["args"] = new JsonArray("Sam") }
        );

        Assert.Equal("hi Sam\n", client.Output());
    }

    [Fact]
    public async Task A_launched_script_may_import_dotnet_namespaces_as_on_the_command_line()
    {
        string program = Script(
            "builder.smolt",
            "import dotnet \"System.Text\" as text\nprint(str(text.StringBuilder(\"ok\")))\n"
        );

        Client client = await new Client().Launched(program);

        Assert.Equal("ok\n", client.Output());
        Assert.Equal(0, client.ExitCode());
    }

    [Fact]
    public async Task A_runtime_error_goes_to_stderr_and_exits_with_70()
    {
        string program = Script("fails.smolt", "print(\"before\")\nprint(nil.size)\n");

        Client client = await new Client().Launched(program);

        Assert.Equal("before\n", client.Output());
        Assert.NotEmpty(client.Output("stderr"));
        Assert.Equal(SmoltDebugAdapter.RuntimeErrorExit, client.ExitCode());
    }

    [Fact]
    public async Task Env_exit_gives_the_exit_code()
    {
        string program = Script(
            "exits.smolt",
            "print(\"before\")\nEnv.exit(4)\nprint(\"after\")\n"
        );

        Client client = await new Client().Launched(program);

        Assert.Equal("before\n", client.Output());
        Assert.Equal(4, client.ExitCode());
    }

    [Fact]
    public async Task A_script_with_syntax_errors_doesnt_run_and_exits_with_65()
    {
        string program = Script("broken.smolt", "print(\"never\")\nlet = 3\n");

        Client client = await new Client().Launched(program);

        Assert.Equal("", client.Output());
        Assert.Contains("line 2", client.Output("stderr"));
        Assert.Equal(SmoltDebugAdapter.ErrorsBeforeRunning, client.ExitCode());
    }

    [Fact]
    public async Task Launching_a_script_that_isnt_there_fails_and_says_why()
    {
        Client client = new();
        await client.Request("initialize");

        JsonObject response = await client.Request(
            "launch",
            new JsonObject { ["program"] = Path.Combine(folder, "missing.smolt") }
        );

        Assert.False(response["success"]!.GetValue<bool>());
        Assert.StartsWith("Can't find the script", response["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_command_the_adapter_doesnt_have_fails_and_the_adapter_carries_on()
    {
        Client client = new();
        await client.Request("initialize");

        JsonObject unknown = await client.Request("restartFrame");
        JsonObject threads = await client.Request("threads");

        Assert.False(unknown["success"]!.GetValue<bool>());
        Assert.Contains("restartFrame", unknown["message"]!.GetValue<string>());
        Assert.Equal("script", threads["body"]!["threads"]![0]!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task Disconnecting_stops_a_script_that_is_still_running()
    {
        string program = Script("forever.smolt", "print(\"started\")\nwhile (true) {}\n");
        Client client = await new Client().Launched(program);
        client.WaitFor("output");

        JsonObject response = await client.Request("disconnect");

        Assert.True(response["success"]!.GetValue<bool>());
        Assert.True(client.Adapter.Disconnected);
        client.WaitFor("terminated");
    }

    [Fact]
    public async Task Over_streams_the_adapter_answers_framed_requests_until_the_client_disconnects()
    {
        MemoryStream input = new(
            Framed(
                new JsonObject
                {
                    ["seq"] = 1,
                    ["type"] = "request",
                    ["command"] = "initialize",
                    ["arguments"] = new JsonObject(),
                },
                new JsonObject
                {
                    ["seq"] = 2,
                    ["type"] = "request",
                    ["command"] = "disconnect",
                }
            )
        );
        MemoryStream output = new();

        int code = await SmoltDebugAdapter.RunAsync(input, output);

        List<JsonObject> messages = [];
        MessageStream reader = new(new MemoryStream(output.ToArray()), Stream.Null);
        while (await reader.ReadAsync() is { } message)
            messages.Add(message);
        Assert.Equal(0, code);
        Assert.Equal(
            ["response initialize", "event initialized", "response disconnect"],
            messages.Select(m => $"{m["type"]} {m["command"] ?? m["event"]}")
        );
        Assert.Equal([1, 2, 3], messages.Select(m => m["seq"]!.GetValue<int>()));
    }

    private static byte[] Framed(params JsonObject[] messages)
    {
        MemoryStream bytes = new();
        foreach (JsonObject message in messages)
        {
            byte[] body = Encoding.UTF8.GetBytes(message.ToJsonString());
            bytes.Write(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
            bytes.Write(body);
        }
        return bytes.ToArray();
    }
}
