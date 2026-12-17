using System.Security.Cryptography;
using System.Text;
using Smolt.Modules;

namespace Smolt.StandardLibrary;

[SmoltModule("Hash")]
[Doc(
    """
    Hashes of text (read as UTF-8) or a list of bytes, written as hex unless asked for "base64" or
    "bytes": Hash.sha256("hello"). Hash.hmac signs data with a key, as webhooks and many web APIs
    ask.
    """
)]
public static class HashModule
{
    private static readonly string[] Algorithms = ["sha256", "sha384", "sha512", "sha1", "md5"];

    [Doc("Returns the SHA-256 hash of text or bytes, as hex, \"base64\" or \"bytes\".")]
    public static object Sha256(object data, string form = "hex") =>
        Written(SHA256.HashData(BytesOf(data, "data")), form);

    [Doc("Returns the SHA-384 hash of text or bytes, as hex, \"base64\" or \"bytes\".")]
    public static object Sha384(object data, string form = "hex") =>
        Written(SHA384.HashData(BytesOf(data, "data")), form);

    [Doc("Returns the SHA-512 hash of text or bytes, as hex, \"base64\" or \"bytes\".")]
    public static object Sha512(object data, string form = "hex") =>
        Written(SHA512.HashData(BytesOf(data, "data")), form);

    [Doc(
        "Returns the SHA-1 hash of text or bytes, as hex, \"base64\" or \"bytes\". Use it to match what another system writes, not to keep anything safe."
    )]
    public static object Sha1(object data, string form = "hex") =>
        Written(SHA1.HashData(BytesOf(data, "data")), form);

    [Doc(
        "Returns the MD5 hash of text or bytes, as hex, \"base64\" or \"bytes\". Use it for checksums another system gives, not to keep anything safe."
    )]
    public static object Md5(object data, string form = "hex") =>
        Written(MD5.HashData(BytesOf(data, "data")), form);

    [Doc(
        "Returns the HMAC of data under a key (each text or bytes) with \"sha256\", \"sha384\", \"sha512\", \"sha1\" or \"md5\", as hex, \"base64\" or \"bytes\": Hash.hmac(\"sha256\", secret, body)."
    )]
    public static object Hmac(string algorithm, object key, object data, string form = "hex")
    {
        byte[] secret = BytesOf(key, "key"),
            message = BytesOf(data, "data");
        byte[] hash = algorithm.ToLowerInvariant() switch
        {
            "sha256" => HMACSHA256.HashData(secret, message),
            "sha384" => HMACSHA384.HashData(secret, message),
            "sha512" => HMACSHA512.HashData(secret, message),
            "sha1" => HMACSHA1.HashData(secret, message),
            "md5" => HMACMD5.HashData(secret, message),
            _ => throw new ScriptError(
                $"There's no hash called \"{algorithm}\". Use one of {string.Join(", ", Algorithms)}."
            ),
        };
        return Written(hash, form);
    }

    [Doc(
        "Compares two hashes or other secrets (text or bytes) in a time that doesn't depend on where they differ, so checking a signature gives nothing away."
    )]
    public static bool Same(object a, object b) =>
        CryptographicOperations.FixedTimeEquals(BytesOf(a, "a"), BytesOf(b, "b"));

    private static byte[] BytesOf(object? value, string name) =>
        value switch
        {
            string text => Encoding.UTF8.GetBytes(text),
            byte[] bytes => bytes,
            IEnumerable<object?> items => items.Select(BytesModule.ByteOf).ToArray(),
            _ => throw new ScriptError(
                $"The {name} must be text or a list of bytes, not {FileModule.Printed(value)}."
            ),
        };

    private static object Written(byte[] hash, string form) =>
        form.ToLowerInvariant() switch
        {
            "hex" => Convert.ToHexStringLower(hash),
            "base64" => Convert.ToBase64String(hash),
            "bytes" => hash,
            _ => throw new ScriptError(
                $"A hash is written as \"hex\", \"base64\" or \"bytes\", not \"{form}\"."
            ),
        };
}
