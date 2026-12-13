using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Smolt.LanguageServer;

/// <summary>
/// LSP's base protocol: each message is a Content-Length header, a blank line and that many
/// bytes of UTF-8 JSON.
/// </summary>
public sealed class MessageStream(Stream input, Stream output)
{
    // Text goes out as UTF-8 rather than \u escapes, as the protocol expects.
    private static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly SemaphoreSlim writing = new(1, 1);

    /// <summary>The next message, or null at the end of the input.</summary>
    /// <exception cref="InvalidDataException">The header or the body isn't valid.</exception>
    public async Task<JsonObject?> ReadAsync(CancellationToken cancellationToken = default)
    {
        int? length = null;
        while (true)
        {
            string? line = await ReadHeaderLineAsync(cancellationToken);
            if (line == null)
                return null;
            if (line.Length == 0)
            {
                if (length != null)
                    break;
                continue;
            }

            int colon = line.IndexOf(':');
            if (
                colon > 0
                && line[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
            )
            {
                if (!int.TryParse(line[(colon + 1)..].Trim(), out int value) || value < 0)
                    throw new InvalidDataException($"Bad Content-Length header: '{line}'.");
                length = value;
            }
        }

        byte[] body = new byte[length.Value];
        await input.ReadExactlyAsync(body, cancellationToken);
        return JsonNode.Parse(body) as JsonObject
            ?? throw new InvalidDataException("A message must be a JSON object.");
    }

    public async Task WriteAsync(JsonObject message, CancellationToken cancellationToken = default)
    {
        byte[] body = Encoding.UTF8.GetBytes(message.ToJsonString(Json));
        byte[] header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");

        await writing.WaitAsync(cancellationToken);
        try
        {
            await output.WriteAsync(header, cancellationToken);
            await output.WriteAsync(body, cancellationToken);
            await output.FlushAsync(cancellationToken);
        }
        finally
        {
            writing.Release();
        }
    }

    // A header line, without its CR LF; null at the end of the input.
    private async Task<string?> ReadHeaderLineAsync(CancellationToken cancellationToken)
    {
        List<byte> bytes = [];
        byte[] one = new byte[1];
        while (true)
        {
            if (await input.ReadAsync(one, cancellationToken) == 0)
                return bytes.Count == 0 ? null : Encoding.ASCII.GetString([.. bytes]);
            if (one[0] == '\n')
                return Encoding.ASCII.GetString([.. bytes]).TrimEnd('\r');
            bytes.Add(one[0]);
        }
    }
}
