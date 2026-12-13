using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Smolt.Runtime;

namespace Smolt.DebugAdapter;

// Breakpoints, pausing, stepping and what a paused script shows.
public sealed partial class SmoltDebugAdapter
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly object gate = new();

    // Each file's breakpoints, as lines they stop on, kept until a debugging run starts.
    private readonly Dictionary<string, int[]> breakpoints = new(PathComparer);

    // Made with the adapter, so a pause asked for before the run starts takes effect on its first line.
    private readonly Debugger debugger;
    private bool attached;

    // While paused: where, the action the script waits for, and the variables the client can expand.
    private PauseInfo? paused;
    private TaskCompletionSource<DebugAction>? resume;
    private readonly List<IReadOnlyList<VariableNode>> references = [];

    private static partial JsonObject Capabilities() =>
        new()
        {
            ["supportsConfigurationDoneRequest"] = true,
            ["supportsTerminateRequest"] = true,
            ["supportsEvaluateForHovers"] = true,
            ["supportsExceptionInfoRequest"] = true,
            ["exceptionBreakpointFilters"] = new JsonArray(
                new JsonObject
                {
                    ["filter"] = "uncaught",
                    ["label"] = "Uncaught Errors",
                    ["default"] = true,
                    ["description"] =
                        "Stop where an error no try/catch will catch happens, before the script ends.",
                },
                new JsonObject
                {
                    ["filter"] = "all",
                    ["label"] = "All Errors",
                    ["default"] = false,
                    ["description"] = "Stop where any error happens, caught or not.",
                }
            ),
        };

    private partial (JsonNode? Body, Func<Task>? After)? Answer(
        string command,
        JsonNode? arguments
    ) =>
        command switch
        {
            "setBreakpoints" => (SetBreakpoints(arguments), null),
            "setExceptionBreakpoints" => (SetExceptionBreakpoints(arguments), null),
            "exceptionInfo" => (ExceptionInfo(), null),
            "continue" => (
                new JsonObject { ["allThreadsContinued"] = true },
                Resume(DebugAction.Continue)
            ),
            "next" => (null, Resume(DebugAction.StepOver)),
            "stepIn" => (null, Resume(DebugAction.StepInto)),
            "stepOut" => (null, Resume(DebugAction.StepOut)),
            "pause" => (null, RequestPause()),
            "stackTrace" => (StackTrace(), null),
            "scopes" => (Scopes(arguments), null),
            "variables" => (Variables(arguments), null),
            "evaluate" => (Evaluate(arguments), null),
            _ => null,
        };

    partial void Attach(SmoltLang smolt)
    {
        lock (gate)
        {
            attached = true;
            foreach ((string path, int[] lines) in breakpoints)
                debugger.SetBreakpoints(KeyOf(path), lines);
        }

        smolt.Debugger = debugger;
    }

    partial void ReleasePause()
    {
        lock (gate)
            resume?.TrySetResult(DebugAction.Stop);
    }

    // The debugger keys the launched script's breakpoints by null and an imported file's by its path.
    private string? KeyOf(string path) =>
        program != null && PathComparer.Equals(path, program) ? null : path;

    // ---- Breakpoints ----

    private JsonObject SetBreakpoints(JsonNode? arguments)
    {
        string path = arguments?["source"]?["path"]?.GetValue<string>() is { Length: > 0 } given
            ? Path.GetFullPath(given)
            : throw new DebugAdapterException(
                "Breakpoints can only be set in a file that has been saved."
            );
        int[] requested = arguments?["breakpoints"] is JsonArray wanted
            ? wanted.Select(b => b?["line"]?.GetValue<int>() ?? 0).ToArray()
            : [];

        AnalysisResult? analysis = null;
        try
        {
            analysis = SmoltLang.Analyze(File.ReadAllText(path), path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        JsonArray answers = [];
        List<int> lines = [];
        foreach (int line in requested)
        {
            int? stops = analysis?.BreakpointLine(line);
            JsonObject answer = new() { ["verified"] = stops != null, ["line"] = stops ?? line };
            if (stops is { } stopLine)
                lines.Add(stopLine);
            else
                answer["message"] =
                    analysis == null
                        ? "Can't read this file."
                        : "No code runs on or after this line.";
            answers.Add(answer);
        }

        lock (gate)
        {
            breakpoints[path] = lines.Distinct().ToArray();
            if (attached)
                debugger.SetBreakpoints(KeyOf(path), breakpoints[path]);
        }

        return new JsonObject { ["breakpoints"] = answers };
    }

    // ---- Errors ----

    // The filters VS Code sends: "all" takes in "uncaught"; none leaves errors to end the run.
    private JsonObject SetExceptionBreakpoints(JsonNode? arguments)
    {
        List<string> filters = arguments?["filters"] is JsonArray given
            ? given.Select(f => f?.GetValue<string>() ?? "").ToList()
            : [];
        debugger.PauseOnErrors =
            filters.Contains("all") ? PauseOnErrors.All
            : filters.Contains("uncaught") ? PauseOnErrors.Uncaught
            : PauseOnErrors.Never;
        return new JsonObject
        {
            ["breakpoints"] = new JsonArray([
                .. filters.Select(_ => (JsonNode)new JsonObject { ["verified"] = true }),
            ]),
        };
    }

    private JsonObject ExceptionInfo()
    {
        lock (gate)
        {
            PauseInfo pause = Paused();
            if (pause.Error == null)
                throw new DebugAdapterException("The script didn't stop at an error.");

            return new JsonObject
            {
                ["exceptionId"] = "Error",
                ["description"] = pause.Error,
                ["breakMode"] =
                    debugger.PauseOnErrors == PauseOnErrors.All ? "always" : "unhandled",
            };
        }
    }

    // ---- Pausing and stepping ----

    // Runs on the script's thread: tells the client, then waits for what to do next.
    private DebugAction OnPause(PauseInfo pause)
    {
        TaskCompletionSource<DebugAction> next = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        lock (gate)
        {
            if (stopping.IsCancellationRequested)
                return DebugAction.Stop;
            paused = pause;
            resume = next;
            references.Clear();
        }

        string reason = pause.Reason switch
        {
            "Breakpoint" => "breakpoint",
            "Step" => "step",
            "Error" => "exception",
            _ => "pause",
        };
        JsonObject stopped = new()
        {
            ["reason"] = reason,
            ["threadId"] = ThreadId,
            ["allThreadsStopped"] = true,
        };
        if (pause.Error != null)
        {
            stopped["description"] = "Paused on error";
            stopped["text"] = pause.Error;
        }
        EventAsync("stopped", stopped).GetAwaiter().GetResult();

        DebugAction action = next.Task.GetAwaiter().GetResult();
        lock (gate)
        {
            paused = null;
            resume = null;
            references.Clear();
        }

        return action;
    }

    // The script carries on once the response has gone, so its next pause comes after it.
    private Func<Task> Resume(DebugAction action)
    {
        TaskCompletionSource<DebugAction> waiting;
        lock (gate)
            waiting = resume ?? throw new DebugAdapterException("The script isn't paused.");

        return () =>
        {
            waiting.TrySetResult(action);
            return Task.CompletedTask;
        };
    }

    private Func<Task>? RequestPause()
    {
        debugger.RequestPause();
        return null;
    }

    // ---- What a paused script shows ----

    private PauseInfo Paused() =>
        paused ?? throw new DebugAdapterException("The script isn't paused.");

    private JsonObject StackTrace()
    {
        lock (gate)
        {
            PauseInfo pause = Paused();
            JsonArray frames = [];
            for (int i = 0; i < pause.Frames.Count; i++)
            {
                StackFrameInfo frame = pause.Frames[i];
                string? path = frame.File ?? program;
                frames.Add(
                    new JsonObject
                    {
                        ["id"] = i + 1,
                        ["name"] = frame.Name,
                        ["source"] = new JsonObject
                        {
                            ["name"] = Path.GetFileName(path),
                            ["path"] = path,
                        },
                        ["line"] = frame.Line,
                        ["column"] = 1,
                    }
                );
            }

            return new JsonObject { ["stackFrames"] = frames, ["totalFrames"] = frames.Count };
        }
    }

    private JsonObject Scopes(JsonNode? arguments)
    {
        lock (gate)
        {
            StackFrameInfo frame = Frame(arguments?["frameId"]?.GetValue<int>() ?? 0);
            JsonArray scopes = [];
            if (frame.Locals.Count > 0)
                scopes.Add(Scope("Locals", "locals", frame.Locals));
            scopes.Add(Scope("Globals", null, Paused().Globals));
            return new JsonObject { ["scopes"] = scopes };
        }
    }

    private JsonObject Scope(string name, string? hint, IReadOnlyList<VariableNode> variables)
    {
        JsonObject scope = new()
        {
            ["name"] = name,
            ["variablesReference"] = Reference(variables),
            ["expensive"] = false,
        };
        if (hint != null)
            scope["presentationHint"] = hint;
        return scope;
    }

    private JsonObject Variables(JsonNode? arguments)
    {
        lock (gate)
        {
            Paused();
            int reference = arguments?["variablesReference"]?.GetValue<int>() ?? 0;
            if (reference < 1 || reference > references.Count)
                throw new DebugAdapterException("Those variables are no longer there.");

            JsonArray variables = [];
            foreach (VariableNode variable in references[reference - 1])
                variables.Add(Variable(variable));
            return new JsonObject { ["variables"] = variables };
        }
    }

    private JsonObject Variable(VariableNode variable) =>
        new()
        {
            ["name"] = variable.Name,
            ["value"] = variable.Value,
            ["type"] = variable.Type,
            ["variablesReference"] = variable.Children.Count > 0 ? Reference(variable.Children) : 0,
        };

    // ---- Hover and watch ----

    // A name, then fields and list indexes: total, order.customer.name, rows[0].id.
    [GeneratedRegex(
        @"^\s*(?<name>[A-Za-z_]\w*)(?<path>(\s*\.\s*[A-Za-z_]\w*|\s*\[\s*\d+\s*\])*)\s*$"
    )]
    private static partial Regex VariablePath();

    [GeneratedRegex(@"[A-Za-z_]\w*|\[\s*\d+\s*\]")]
    private static partial Regex PathStep();

    /// <summary>
    /// A variable's value, and the fields and items it holds, for a hover or a watch: looked for
    /// in the frame's locals, innermost first, then in the globals.
    /// </summary>
    private JsonObject Evaluate(JsonNode? arguments)
    {
        string expression = arguments?["expression"]?.GetValue<string>() ?? "";
        Match match = VariablePath().Match(expression);
        if (!match.Success)
            throw new DebugAdapterException(
                "Only variables, their fields and list items can be shown."
            );

        lock (gate)
        {
            PauseInfo pause = Paused();
            int frameId = arguments?["frameId"]?.GetValue<int>() ?? 1;
            IReadOnlyList<VariableNode> locals =
                frameId >= 1 && frameId <= pause.Frames.Count
                    ? pause.Frames[frameId - 1].Locals
                    : [];

            string name = match.Groups["name"].Value;
            VariableNode variable = locals.FirstOrDefault(v => v.Name == name)
                ?? pause.Globals.FirstOrDefault(v => v.Name == name)
                ?? throw new DebugAdapterException($"'{name}' isn't in scope here.");

            foreach (Match step in PathStep().Matches(match.Groups["path"].Value))
            {
                string child = step.Value.StartsWith('[')
                    ? "[" + step.Value.Trim('[', ']', ' ') + "]"
                    : step.Value;
                variable = (
                    child.StartsWith('[')
                        ? variable.Children.FirstOrDefault(c => c.Name == child)
                        : variable.Field(child)
                )
                    ?? throw new DebugAdapterException(
                        $"'{expression.Trim()}' has no {(child.StartsWith('[') ? "item " + child : "field '" + child + "'")}."
                    );
            }

            return new JsonObject
            {
                ["result"] = variable.Value,
                ["type"] = variable.Type,
                ["variablesReference"] =
                    variable.Children.Count > 0 ? Reference(variable.Children) : 0,
            };
        }
    }

    private StackFrameInfo Frame(int id)
    {
        PauseInfo pause = Paused();
        return id >= 1 && id <= pause.Frames.Count
            ? pause.Frames[id - 1]
            : throw new DebugAdapterException("There's no such call.");
    }

    // A handle the client passes back to see these variables; good until the script carries on.
    private int Reference(IReadOnlyList<VariableNode> variables)
    {
        references.Add(variables);
        return references.Count;
    }
}
