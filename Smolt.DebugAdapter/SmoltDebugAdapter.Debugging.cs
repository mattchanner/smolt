using System.Text.Json.Nodes;

namespace Smolt.DebugAdapter;

// Breakpoints, pausing, stepping and what a paused script shows.
public sealed partial class SmoltDebugAdapter
{
    private static partial JsonObject Capabilities() => new()
    {
        ["supportsConfigurationDoneRequest"] = true,
        ["supportsTerminateRequest"] = true
    };

    private partial JsonNode? Answer(string command, JsonNode? arguments) => null;
}
