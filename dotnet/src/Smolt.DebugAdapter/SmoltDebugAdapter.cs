using System.Text.Json.Nodes;
using Smolt.LanguageServer;
using Smolt.Runtime;

namespace Smolt.DebugAdapter;

/// <summary>
/// A debug adapter for Smolt: runs one script under the Debug Adapter Protocol, sending its
/// output to the client and, when debugging, pausing it where the client asks.
/// </summary>
/// <remarks>
/// Lines are 1-based and paths are file system paths, DAP's defaults, which VS Code uses.
/// </remarks>
public sealed partial class SmoltDebugAdapter
{
    /// <summary>The exit code for a script with errors found before it runs, as <c>smolt script.smolt</c> gives.</summary>
    public const int ErrorsBeforeRunning = 65;

    /// <summary>The exit code for a script that stopped with a runtime error.</summary>
    public const int RuntimeErrorExit = 70;

    private readonly Func<JsonObject, Task> send;
    private readonly TaskCompletionSource configured = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private readonly CancellationTokenSource stopping = new();
    private int sequence;

    private string? program;
    private Task? run;

    /// <param name="send">Sends a message to the client: a response or an event.</param>
    public SmoltDebugAdapter(Func<JsonObject, Task> send)
    {
        this.send = send;
        debugger = new Debugger(OnPause);
    }

    /// <summary>True once the client has disconnected.</summary>
    public bool Disconnected { get; private set; }

    /// <summary>Runs an adapter over a pair of streams, such as standard input and output, until the client disconnects.</summary>
    /// <returns>0 after a disconnect; 1 if the input ends first.</returns>
    public static async Task<int> RunAsync(
        Stream input,
        Stream output,
        CancellationToken cancellationToken = default
    )
    {
        MessageStream stream = new(input, output);
        SmoltDebugAdapter adapter = new(message => stream.WriteAsync(message, cancellationToken));

        while (!adapter.Disconnected && await stream.ReadAsync(cancellationToken) is { } message)
        {
            if (message["type"]?.GetValue<string>() == "request")
                await adapter.HandleAsync(message);
        }

        if (!adapter.Disconnected)
            await adapter.StopAsync();
        return adapter.Disconnected ? 0 : 1;
    }

    /// <summary>Answers a request, then does anything that must follow its response, such as an event.</summary>
    public async Task HandleAsync(JsonObject request)
    {
        string command = request["command"]?.GetValue<string>() ?? "";
        JsonNode? arguments = request["arguments"];

        JsonObject response = new()
        {
            ["type"] = "response",
            ["request_seq"] = request["seq"]?.GetValue<int>() ?? 0,
            ["command"] = command,
        };

        Func<Task>? after = null;
        try
        {
            (JsonNode? body, after) = await AnswerAsync(command, arguments);
            response["success"] = true;
            if (body != null)
                response["body"] = body;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            response["success"] = false;
            response["message"] = e.Message;
            response["body"] = new JsonObject
            {
                ["error"] = new JsonObject { ["id"] = 1, ["format"] = e.Message },
            };
        }

        await SendAsync(response);
        if (after != null)
            await after();
    }

    private async Task<(JsonNode? Body, Func<Task>? After)> AnswerAsync(
        string command,
        JsonNode? arguments
    )
    {
        switch (command)
        {
            case "initialize":
                return (Capabilities(), () => EventAsync("initialized"));
            case "launch":
                Launch(arguments);
                return (null, null);
            case "configurationDone":
                return (null, () =>
                {
                    configured.TrySetResult();
                    return Task.CompletedTask;
                });
            case "threads":
                return (
                    new JsonObject
                    {
                        ["threads"] = new JsonArray(
                            new JsonObject { ["id"] = ThreadId, ["name"] = "script" }
                        ),
                    },
                    null
                );
            case "terminate":
                return (null, StopAsync);
            case "disconnect":
                await StopAsync();
                Disconnected = true;
                return (null, null);
            default:
                return Answer(command, arguments)
                    ?? throw new DebugAdapterException(
                        $"The Smolt debugger doesn't do '{command}'."
                    );
        }
    }

    private const int ThreadId = 1;

    private static partial JsonObject Capabilities();

    /// <summary>The debugging requests, with anything to do after the response; null for a command the adapter doesn't have.</summary>
    private partial (JsonNode? Body, Func<Task>? After)? Answer(
        string command,
        JsonNode? arguments
    );

    // ---- Running ----

    private void Launch(JsonNode? arguments)
    {
        if (run != null)
            throw new DebugAdapterException("A script is already running.");

        string path = arguments?["program"]?.GetValue<string>() is { Length: > 0 } given
            ? Path.GetFullPath(given)
            : throw new DebugAdapterException(
                "The launch configuration needs a 'program': the script to run."
            );
        if (!File.Exists(path))
            throw new DebugAdapterException($"Can't find the script '{path}'.");

        string[] scriptArguments = arguments?["args"] is JsonArray args
            ? args.Select(a => a?.GetValue<string>() ?? "").ToArray()
            : [];
        bool debugging = arguments?["noDebug"]?.GetValue<bool>() != true;

        program = path;
        if (arguments?["tests"] is JsonArray named)
        {
            List<string> tests = TestsToRun(
                path,
                named.Select(t => t?.GetValue<string>() ?? "").ToList()
            );
            run = RunTestsAsync(path, tests, debugging);
            return;
        }

        run = RunScriptAsync(path, scriptArguments, debugging);
    }

    // The script starts once the client has sent its breakpoints and said configurationDone.
    private async Task RunScriptAsync(string path, string[] arguments, bool debugging)
    {
        await configured
            .Task.WaitAsync(stopping.Token)
            .ContinueWith(_ => { }, TaskScheduler.Default);
        if (stopping.IsCancellationRequested)
        {
            await EventAsync("terminated");
            return;
        }

        OutputEventWriter output = new(text => Output("stdout", text));
        OutputEventWriter errors = new(text => Output("stderr", text));

        // Standard input carries the protocol, so the script reads an empty input.
        SmoltLang smolt = new(output, errors, TextReader.Null)
        {
            BaseDirectory = Path.GetDirectoryName(path),
            Arguments = arguments,
            // As on the command line, which this runs scripts for.
            Imports = ImportPolicy.DotNet,
            Http = ScriptHttp.Unrestricted,
        };
        if (debugging)
            Attach(smolt);

        try
        {
            await smolt.RunAsync(File.ReadAllText(path), stopping.Token);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            errors.WriteLine($"Can't read the script: {e.Message}");
        }
        finally
        {
            output.Flush();
            errors.Flush();
        }

        int exitCode =
            smolt.HasError ? ErrorsBeforeRunning
            : smolt.HasRuntimeError ? RuntimeErrorExit
            : smolt.ExitCode ?? 0;
        await EventAsync("exited", new JsonObject { ["exitCode"] = exitCode });
        await EventAsync("terminated");
    }

    // ---- Tests ----

    /// <summary>The tests to run, in the file's order: those named, or all of them when none are.</summary>
    private static List<string> TestsToRun(string path, List<string> named)
    {
        List<string> tests = TestRunner
            .Find(SmoltLang.Analyze(File.ReadAllText(path), path))
            .Select(f => f.Name.Lexeme)
            .ToList();
        if (named.FirstOrDefault(name => !tests.Contains(name)) is { } missing)
            throw new DebugAdapterException(
                $"{Path.GetFileName(path)} has no test named '{missing}'."
            );
        return named.Count == 0 ? tests : tests.Where(named.Contains).ToList();
    }

    /// <summary>
    /// Runs tests as <c>smolt test</c> does, each after a fresh run of the script, and sends a
    /// "smoltTest" event as each starts and ends: "test", "state" (started, passed or failed),
    /// and for a failure the error's "message", "line", "column" and "file".
    /// </summary>
    private async Task RunTestsAsync(string path, List<string> tests, bool debugging)
    {
        await configured
            .Task.WaitAsync(stopping.Token)
            .ContinueWith(_ => { }, TaskScheduler.Default);

        OutputEventWriter output = new(text => Output("stdout", text));
        OutputEventWriter errors = new(text => Output("stderr", text));
        int failed = 0;
        try
        {
            string source = File.ReadAllText(path);
            foreach (string test in tests)
            {
                if (stopping.IsCancellationRequested)
                    break;

                await EventAsync(
                    "smoltTest",
                    new JsonObject { ["test"] = test, ["state"] = "started" }
                );
                TestOutcome outcome = await TestRunner.RunTestAsync(
                    source,
                    path,
                    test,
                    output,
                    errors,
                    smolt =>
                    {
                        smolt.Imports = ImportPolicy.DotNet;
                        smolt.Http = ScriptHttp.Unrestricted;
                        if (debugging)
                            Attach(smolt);
                    },
                    stopping.Token
                );
                if (stopping.IsCancellationRequested)
                    break;

                JsonObject report = new()
                {
                    ["test"] = test,
                    ["state"] = outcome.Passed ? "passed" : "failed",
                    ["duration"] = outcome.Duration.TotalMilliseconds,
                };
                if (outcome.Error is { } error)
                {
                    failed++;
                    report["message"] = error.Message;
                    report["line"] = error.Line;
                    report["column"] = error.Column;
                    report["file"] = error.File ?? path;
                }

                Output("console", $"{(outcome.Passed ? "ok" : "FAILED"), -8}{test}\n");
                await EventAsync("smoltTest", report);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            errors.WriteLine($"Can't read the script: {e.Message}");
            failed++;
        }
        finally
        {
            output.Flush();
            errors.Flush();
        }

        await EventAsync("exited", new JsonObject { ["exitCode"] = failed == 0 ? 0 : 1 });
        await EventAsync("terminated");
    }

    /// <summary>Lets a debugging run pause; without it, the script runs straight through.</summary>
    partial void Attach(SmoltLang smolt);

    /// <summary>Lets a paused script go so that it can stop.</summary>
    partial void ReleasePause();

    /// <summary>Stops the script, if it is running, and waits a moment for it to end.</summary>
    private async Task StopAsync()
    {
        stopping.Cancel();
        ReleasePause();
        if (run != null)
            await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(2)));
    }

    private void Output(string category, string text) =>
        EventAsync("output", new JsonObject { ["category"] = category, ["output"] = text })
            .GetAwaiter()
            .GetResult();

    // ---- Messages ----

    private Task EventAsync(string name, JsonObject? body = null)
    {
        JsonObject message = new() { ["type"] = "event", ["event"] = name };
        if (body != null)
            message["body"] = body;
        return SendAsync(message);
    }

    private Task SendAsync(JsonObject message)
    {
        message["seq"] = Interlocked.Increment(ref sequence);
        return send(message);
    }
}
