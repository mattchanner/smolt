using System.Text.Json.Nodes;

namespace Smolt.LanguageServer;

/// <summary>What the server offers beyond keeping documents and their problems.</summary>
public sealed partial class SmoltLanguageServer
{
    private static partial JsonObject Capabilities() => new()
    {
        // Full text on each change.
        ["textDocumentSync"] = new JsonObject { ["openClose"] = true, ["change"] = 1 }
    };

    private partial JsonNode? Answer(string method, JsonNode? parameters) =>
        throw new LspException(LspException.MethodNotFound, $"The server has no method '{method}'.");
}
