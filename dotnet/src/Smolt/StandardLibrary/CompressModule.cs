using System.IO.Compression;
using Smolt.Modules;
using Smolt.Runtime;

namespace Smolt.StandardLibrary;

[SmoltModule("Compress")]
[Doc(
    "Compressing and decompressing lists of bytes in the formats .NET has: \"gzip\" (.gz files), \"zlib\" (as PNG uses), \"deflate\" (raw, as zip entries hold) and \"brotli\"."
)]
public static class CompressModule
{
    [Doc(
        "Returns the bytes compressed, as gzip unless another format is named: \"zlib\", \"deflate\" or \"brotli\"."
    )]
    public static byte[] Compress(byte[] bytes, string format = "gzip")
    {
        using MemoryStream output = new();
        using (Stream compressor = StreamFor(output, format, CompressionMode.Compress))
            compressor.Write(bytes);
        return output.ToArray();
    }

    [Doc(
        "Returns the bytes decompressed, read as gzip unless another format is named: \"zlib\", \"deflate\" or \"brotli\". Data that isn't in the format is an error."
    )]
    public static byte[] Decompress(IScriptContext script, byte[] bytes, string format = "gzip")
    {
        using MemoryStream input = new(bytes);
        using Stream decompressor = StreamFor(input, format, CompressionMode.Decompress);
        using MemoryStream output = new();
        byte[] buffer = new byte[81920];
        try
        {
            int read;
            while ((read = decompressor.Read(buffer)) > 0)
            {
                // Data that grows a lot becomes a value per byte, so under a memory limit,
                // reserve room for all of it so far before going on.
                if (script is Interpreter { MaxMemory: not null } interpreter)
                    interpreter.Reserve(Interpreter.BytesPerItem * (output.Length + read));
                output.Write(buffer, 0, read);
            }
        }
        catch (InvalidDataException e)
        {
            throw new ScriptError($"The data isn't valid {format.ToLowerInvariant()}: {e.Message}");
        }

        return output.ToArray();
    }

    private static Stream StreamFor(Stream stream, string format, CompressionMode mode) =>
        format.ToLowerInvariant() switch
        {
            "gzip" => new GZipStream(stream, mode, leaveOpen: true),
            "zlib" => new ZLibStream(stream, mode, leaveOpen: true),
            "deflate" => new DeflateStream(stream, mode, leaveOpen: true),
            "brotli" => new BrotliStream(stream, mode, leaveOpen: true),
            _ => throw new ScriptError(
                $"Unknown format \"{format}\": use \"gzip\", \"zlib\", \"deflate\" or \"brotli\"."
            ),
        };
}
