using System.Text.Json.Nodes;
using Client = Smolt.Tests.DebugAdapterTests.Client;

namespace Smolt.Tests;

/// <summary>The debug adapter running a script's tests, as a test explorer's Debug does.</summary>
public sealed class DebugAdapterTestingTests : IDisposable
{
    private const string Tests = """
        print("setting up")
        fun add(a, b) { return a + b }
        fun testAdds() {
            print("adding")
            assert(add(1, 2) == 3)
        }
        fun testFails() {
            let sum = add(1, 1)
            assert(sum == 3, "1 + 1 isn't 3")
        }
        fun testOther() {}
        """;

    private readonly string folder = Path.Combine(
        Path.GetTempPath(),
        "smolt-dap-" + Guid.NewGuid().ToString("N")
    );

    public DebugAdapterTestingTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, true);

    private string Script()
    {
        string path = Path.Combine(folder, "maths.smolt");
        File.WriteAllText(path, Tests);
        return path;
    }

    private static JsonObject Launch(bool debug, params string[] tests) =>
        new()
        {
            ["noDebug"] = !debug,
            ["tests"] = new JsonArray(tests.Select(t => (JsonNode)t).ToArray()),
        };

    private static List<string> Reports(Client client) =>
        client
            .Events("smoltTest")
            .Select(e => $"{e["body"]!["test"]} {e["body"]!["state"]}")
            .ToList();

    [Fact]
    public async Task Tests_named_in_the_launch_run_and_report_each_as_an_event()
    {
        Client client = await new Client().Launched(
            Script(),
            Launch(false, "testFails", "testAdds")
        );

        Assert.Equal(1, client.ExitCode());
        client.WaitFor("terminated");
        Assert.Equal(
            ["testAdds started", "testAdds passed", "testFails started", "testFails failed"],
            Reports(client)
        );

        JsonNode failed = client.Events("smoltTest")[3]["body"]!;
        Assert.Equal(
            "1 + 1 isn't 3",
            failed["message"]!.GetValue<string>().Replace("Assertion failed: ", "")
        );
        Assert.Equal(9, failed["line"]!.GetValue<int>());
        Assert.Equal(Path.Combine(folder, "maths.smolt"), failed["file"]!.GetValue<string>());
        Assert.Contains("adding", client.Output());
    }

    [Fact]
    public async Task A_breakpoint_in_a_test_pauses_it()
    {
        string program = Script();
        Client client = new();
        await client.Launched(program, Launch(true, "testFails"), configure: () =>
            client.Request(
                "setBreakpoints",
                new JsonObject
                {
                    ["source"] = new JsonObject { ["path"] = program },
                    ["breakpoints"] = new JsonArray(new JsonObject { ["line"] = 9 }),
                }
            )
        );

        JsonObject stopped = client.WaitFor("stopped");
        Assert.Equal("breakpoint", stopped["body"]!["reason"]!.GetValue<string>());
        JsonArray frames = (
            await client.Request("stackTrace", new JsonObject { ["threadId"] = 1 })
        )["body"]!["stackFrames"]!.AsArray();
        Assert.Equal("testFails", frames[0]!["name"]!.GetValue<string>());
        Assert.Equal(9, frames[0]!["line"]!.GetValue<int>());

        await client.Request("continue", new JsonObject { ["threadId"] = 1 });

        Assert.Equal(1, client.ExitCode());
        Assert.Equal(["testFails started", "testFails failed"], Reports(client));
    }

    [Fact]
    public async Task A_test_the_script_doesnt_have_fails_the_launch()
    {
        Client client = new();
        await client.Request("initialize");

        JsonObject launch = await client.Request(
            "launch",
            new JsonObject { ["program"] = Script(), ["tests"] = new JsonArray("testDivides") }
        );

        Assert.False(launch["success"]!.GetValue<bool>());
        Assert.Equal(
            "maths.smolt has no test named 'testDivides'.",
            launch["message"]!.GetValue<string>()
        );
    }
}
