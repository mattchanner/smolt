using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Smolt.LanguageServer;

/// <summary>A JSON-RPC error to send back for a request.</summary>
public sealed class LspException(int code, string message) : Exception(message)
{
    public const int InvalidRequest = -32600;
    public const int MethodNotFound = -32601;
    public const int InvalidParams = -32602;
    public const int ServerNotInitialized = -32002;
    public const int RequestFailed = -32803;

    public int Code { get; } = code;
}

/// <summary>
/// Positions and ranges between LSP and Smolt. LSP counts lines and UTF-16 characters from 0;
/// Smolt counts lines and characters (also UTF-16 code units) from 1, so each is one apart.
/// </summary>
internal static partial class Lsp
{
    public static JsonObject Position(int line, int column) =>
        new() { ["line"] = Math.Max(line - 1, 0), ["character"] = Math.Max(column - 1, 0) };

    /// <summary>A range on one line, from a 1-based line and column and a length.</summary>
    public static JsonObject Range(int line, int column, int length) =>
        new()
        {
            ["start"] = Position(line, column),
            ["end"] = Position(line, column + Math.Max(length, 0)),
        };

    public static JsonObject Range(int line, int column, int endLine, int endColumn) =>
        new() { ["start"] = Position(line, column), ["end"] = Position(endLine, endColumn) };

    /// <summary>A 1-based line and column from an LSP position.</summary>
    public static (int Line, int Column) FromPosition(JsonNode? position)
    {
        if (
            position?["line"]?.GetValue<int>() is not { } line
            || position["character"]?.GetValue<int>() is not { } character
        )
            throw new LspException(
                LspException.InvalidParams,
                "Expected a position with a line and a character."
            );
        return (line + 1, character + 1);
    }

    public static string Text(JsonNode? node, string name) =>
        node?[name]?.GetValue<string>()
        ?? throw new LspException(LspException.InvalidParams, $"Expected '{name}'.");

    /// <summary>The file a document's URI names; null for one that isn't a file, such as an unsaved one.</summary>
    /// <remarks>VS Code escapes a drive's colon, as in file:///c%3A/Users, which Uri leaves in the path, so it is unescaped first.</remarks>
    public static string? PathOf(string uri) =>
        Uri.TryCreate(EscapedDrive().Replace(uri, "file:///$1:"), UriKind.Absolute, out Uri? parsed)
        && parsed.IsFile
            ? Path.GetFullPath(parsed.LocalPath)
            : null;

    [GeneratedRegex("^file:///([A-Za-z])%3[Aa]")]
    private static partial Regex EscapedDrive();

    public static string UriOf(string path) => new Uri(Path.GetFullPath(path)).AbsoluteUri;
}
