using System.Text.Json.Nodes;
using Client = Smolt.Tests.DebugAdapterTests.Client;

namespace Smolt.Tests;

/// <summary>The debug adapter's breakpoints, pausing, stepping, call stack and variables.</summary>
public sealed class DebugAdapterDebuggingTests : IDisposable
{
    private const string Script = """
        let total = 0;
        fun add(n) {
          let doubled = n * 2;
          total += doubled;
          return doubled;
        }

        let items = [1, 2];
        for (let i in items) {
          add(i);
        }
        print total;
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "smolt-dap-" + Guid.NewGuid().ToString("N"));

    public DebugAdapterDebuggingTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, true);

    private string File(string name, string source)
    {
        string path = Path.Combine(folder, name);
        System.IO.File.WriteAllText(path, source);
        return path;
    }

    private static JsonObject Breakpoints(string path, params int[] lines) => new()
    {
        ["source"] = new JsonObject { ["path"] = path },
        ["breakpoints"] = new JsonArray(lines.Select(l => (JsonNode)new JsonObject { ["line"] = l }).ToArray())
    };

    /// <summary>Launches a script with breakpoints, as VS Code does: set before configuration is done.</summary>
    private static async Task<Client> Debug(string program, params int[] lines)
    {
        Client client = new();
        return await client.Launched(program, configure: () => client.Request("setBreakpoints", Breakpoints(program, lines)));
    }

    private static async Task<JsonArray> Frames(Client client) =>
        (await client.Request("stackTrace", new JsonObject { ["threadId"] = 1 }))["body"]!["stackFrames"]!.AsArray();

    private static async Task<string> Where(Client client)
    {
        JsonNode top = (await Frames(client))[0]!;
        return $"{top["name"]} {top["line"]}";
    }

    private static async Task<List<string>> Variables(Client client, int reference) =>
        (await client.Request("variables", new JsonObject { ["variablesReference"] = reference }))["body"]!["variables"]!.AsArray()
        .Select(v => $"{v!["name"]} = {v["value"]}").ToList();

    private static async Task<int> ScopeReference(Client client, string name, int frameId = 1) =>
        (await client.Request("scopes", new JsonObject { ["frameId"] = frameId }))["body"]!["scopes"]!.AsArray()
        .Single(s => s!["name"]!.GetValue<string>() == name)!["variablesReference"]!.GetValue<int>();

    [Fact]
    public async Task Breakpoints_are_verified_and_moved_to_the_line_they_stop_on()
    {
        string program = File("script.smolt", Script);
        Client client = new();
        await client.Request("initialize");

        JsonObject response = await client.Request("setBreakpoints", Breakpoints(program, 3, 7, 13));

        JsonArray answers = response["body"]!["breakpoints"]!.AsArray();
        Assert.Equal(["True 3", "True 8", "False 13"],
            answers.Select(b => $"{b!["verified"]!.GetValue<bool>()} {b["line"]}"));
        Assert.Equal("No code runs on or after this line.", answers[2]!["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_breakpoint_stops_the_script_and_the_stack_says_where()
    {
        string program = File("script.smolt", Script);

        Client client = await Debug(program, 3);
        JsonObject stopped = client.WaitFor("stopped");

        Assert.Equal("breakpoint", stopped["body"]!["reason"]!.GetValue<string>());
        JsonArray frames = await Frames(client);
        Assert.Equal(["add 3", "script 10"], frames.Select(f => $"{f!["name"]} {f["line"]}"));
        Assert.Equal(program, frames[0]!["source"]!["path"]!.GetValue<string>());
        Assert.Empty(client.Events("output"));
    }

    [Fact]
    public async Task Continue_runs_to_the_next_breakpoint_and_then_to_the_end()
    {
        string program = File("script.smolt", Script);
        Client client = await Debug(program, 3);
        client.WaitFor("stopped");

        await client.Request("continue", new JsonObject { ["threadId"] = 1 });
        client.WaitFor("stopped", 2);
        await client.Request("continue", new JsonObject { ["threadId"] = 1 });

        Assert.Equal("6\n", client.Output());
        Assert.Equal(2, client.Events("stopped").Count);
    }

    [Fact]
    public async Task Next_step_in_and_step_out_move_through_the_script()
    {
        string program = File("script.smolt", Script);
        Client client = await Debug(program, 10);
        List<string> visited = [];

        client.WaitFor("stopped");
        visited.Add(await Where(client));
        await client.Request("stepIn", new JsonObject { ["threadId"] = 1 });
        client.WaitFor("stopped", 2);
        visited.Add(await Where(client));
        await client.Request("next", new JsonObject { ["threadId"] = 1 });
        client.WaitFor("stopped", 3);
        visited.Add(await Where(client));
        await client.Request("stepOut", new JsonObject { ["threadId"] = 1 });
        client.WaitFor("stopped", 4);
        visited.Add(await Where(client));

        Assert.Equal(["script 10", "add 3", "add 4", "script 10"], visited);
        Assert.Equal("step", client.Events("stopped")[1]["body"]!["reason"]!.GetValue<string>());
    }

    [Fact]
    public async Task Variables_show_a_frames_locals_the_globals_and_what_a_list_holds()
    {
        string program = File("script.smolt", Script);
        Client client = await Debug(program, 4);
        client.WaitFor("stopped");

        List<string> locals = await Variables(client, await ScopeReference(client, "Locals"));
        JsonArray globals = (await client.Request("variables", new JsonObject
        {
            ["variablesReference"] = await ScopeReference(client, "Globals")
        }))["body"]!["variables"]!.AsArray();
        JsonNode items = globals.Single(v => v!["name"]!.GetValue<string>() == "items")!;

        Assert.Equal(["n = 1", "doubled = 2"], locals);
        Assert.Equal("list (2)", items["type"]!.GetValue<string>());
        Assert.Equal(["[0] = 1", "[1] = 2"], await Variables(client, items["variablesReference"]!.GetValue<int>()));
    }

    [Fact]
    public async Task A_breakpoint_in_an_imported_file_stops_there()
    {
        string lib = File("lib.smolt", "fun shout(word) {\n  return word.upper()\n}\n");
        string program = File("main.smolt", "import \"lib\" as lib\nprint lib.shout(\"hey\")\n");
        Client client = new();
        await client.Launched(program, configure: () => client.Request("setBreakpoints", Breakpoints(lib, 2)));

        client.WaitFor("stopped");
        JsonArray frames = await Frames(client);

        Assert.Equal("shout 2", await Where(client));
        Assert.Equal(lib, frames[0]!["source"]!["path"]!.GetValue<string>());
        Assert.Equal(program, frames[^1]!["source"]!["path"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_breakpoint_set_while_paused_applies_when_the_script_carries_on()
    {
        string program = File("script.smolt", Script);
        Client client = await Debug(program, 8);
        client.WaitFor("stopped");

        await client.Request("setBreakpoints", Breakpoints(program, 12));
        await client.Request("continue", new JsonObject { ["threadId"] = 1 });
        client.WaitFor("stopped", 2);

        Assert.Equal("script 12", await Where(client));
    }

    [Fact]
    public async Task Pause_stops_a_running_script()
    {
        string program = File("forever.smolt", "let n = 0\nwhile (true) {\n  n += 1\n}\n");
        Client client = await Debug(program);

        await client.Request("pause", new JsonObject { ["threadId"] = 1 });
        JsonObject stopped = client.WaitFor("stopped");

        Assert.Equal("pause", stopped["body"]!["reason"]!.GetValue<string>());
        await client.Request("disconnect");
        client.WaitFor("terminated");
    }

    [Fact]
    public async Task Running_without_debugging_ignores_breakpoints()
    {
        string program = File("script.smolt", Script);
        Client client = new();
        await client.Launched(program, new JsonObject { ["noDebug"] = true },
            () => client.Request("setBreakpoints", Breakpoints(program, 3)));

        Assert.Equal("6\n", client.Output());
        Assert.Empty(client.Events("stopped"));
    }

    [Fact]
    public async Task The_stack_of_a_script_that_isnt_paused_is_an_error()
    {
        string program = File("script.smolt", Script);
        Client client = await Debug(program);
        client.WaitFor("terminated");

        JsonObject response = await client.Request("stackTrace", new JsonObject { ["threadId"] = 1 });

        Assert.False(response["success"]!.GetValue<bool>());
        Assert.Equal("The script isn't paused.", response["message"]!.GetValue<string>());
    }

    private static async Task<JsonObject> Evaluate(Client client, string expression, int frameId = 1) =>
        await client.Request("evaluate", new JsonObject { ["expression"] = expression, ["frameId"] = frameId, ["context"] = "hover" });

    [Fact]
    public async Task Evaluate_shows_a_local_a_global_and_a_list_item()
    {
        string program = File("script.smolt", Script);
        Client client = await Debug(program, 4);
        client.WaitFor("stopped");

        Assert.Equal("2", (await Evaluate(client, "doubled"))["body"]!["result"]!.GetValue<string>());
        Assert.Equal("0", (await Evaluate(client, "total"))["body"]!["result"]!.GetValue<string>());
        Assert.Equal("2", (await Evaluate(client, "items[1]"))["body"]!["result"]!.GetValue<string>());
        Assert.Equal("[1, 2]", (await Evaluate(client, "items", frameId: 2))["body"]!["result"]!.GetValue<string>());
    }

    [Fact]
    public async Task Evaluate_follows_fields_and_lets_the_client_expand_what_it_finds()
    {
        string program = File("orders.smolt", """
            class Customer {
              init(name) { self.name = name; }
            }
            class Order {
              init(customer) { self.customer = customer; self.lines = ["tea"]; }
            }
            let order = Order(Customer("Ada"));
            print order.customer.name;
            """);
        Client client = await Debug(program, 8);
        client.WaitFor("stopped");

        JsonObject name = await Evaluate(client, "order.customer.name");
        JsonObject customer = await Evaluate(client, "order . customer");

        Assert.Equal("\"Ada\"", name["body"]!["result"]!.GetValue<string>());
        Assert.Equal(0, name["body"]!["variablesReference"]!.GetValue<int>());
        Assert.Equal(["name = \"Ada\""], await Variables(client, customer["body"]!["variablesReference"]!.GetValue<int>()));
    }

    [Fact]
    public async Task Evaluate_says_why_it_cant_show_something()
    {
        string program = File("script.smolt", Script);
        Client client = await Debug(program, 4);
        client.WaitFor("stopped");

        Assert.Equal("'missing' isn't in scope here.", (await Evaluate(client, "missing"))["message"]!.GetValue<string>());
        Assert.Equal("'items[5]' has no item [5].", (await Evaluate(client, "items[5]"))["message"]!.GetValue<string>());
        Assert.Equal("Only variables, their fields and list items can be shown.",
            (await Evaluate(client, "total + 1"))["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task Disconnecting_while_paused_ends_the_run()
    {
        string program = File("script.smolt", Script);
        Client client = await Debug(program, 3);
        client.WaitFor("stopped");

        await client.Request("disconnect");

        client.WaitFor("terminated");
        Assert.Equal("", client.Output());
    }
}
