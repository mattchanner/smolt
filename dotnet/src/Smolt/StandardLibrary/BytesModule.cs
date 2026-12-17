using System.Text;
using Smolt.Modules;

namespace Smolt.StandardLibrary;

[SmoltModule("Bytes")]
[Doc(
    "Working with binary data held as a list of bytes: numbers from 0 to 255, as File.readBytes and an Http response's bytes give. Turns bytes into text and back, reads and writes whole numbers stored in them, and converts to hexadecimal and base64."
)]
public static class BytesModule
{
    [Doc(
        "Returns the bytes that encode the text: in UTF-8 unless another encoding is named (\"latin1\", \"ascii\", \"utf-16\", \"utf-16be\" or \"utf-32\"). In latin1 each character below 256 is one byte of that value."
    )]
    public static byte[] FromText(string text, string encoding = "utf-8") =>
        EncodingOf(encoding).GetBytes(text);

    [Doc(
        "Returns the text the bytes encode: in UTF-8 unless another encoding is named, as for fromText. In latin1 every byte is the character with its value, so any bytes can be read."
    )]
    public static string ToText(byte[] bytes, string encoding = "utf-8") =>
        EncodingOf(encoding).GetString(bytes);

    [Doc(
        "Returns the bytes as hexadecimal, two lower-case digits each, with the separator between them if one is given: Bytes.hex([120, 156]) is \"789c\"."
    )]
    public static string Hex(byte[] bytes, string separator = "") =>
        separator == ""
            ? Convert.ToHexStringLower(bytes)
            : string.Join(separator, bytes.Select(b => b.ToString("x2")));

    [Doc(
        "Returns the bytes written in hexadecimal, two digits each, in either case. Spaces, line breaks and colons between them are skipped."
    )]
    public static byte[] FromHex(string text)
    {
        string digits = new(text.Where(c => !char.IsWhiteSpace(c) && c != ':').ToArray());
        try
        {
            return Convert.FromHexString(digits);
        }
        catch (FormatException)
        {
            throw new ScriptError(
                digits.Length % 2 == 1
                    ? "Bytes.fromHex needs two digits for each byte, but there is an odd number."
                    : "Bytes.fromHex was given something that isn't a hexadecimal digit."
            );
        }
    }

    [Doc("Returns the bytes in base64, as email attachments and data URLs carry them.")]
    public static string Base64(byte[] bytes) => Convert.ToBase64String(bytes);

    [Doc("Returns the bytes base64 text stands for. Line breaks and spaces in it are skipped.")]
    public static byte[] FromBase64(string text)
    {
        try
        {
            return Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            throw new ScriptError("Bytes.fromBase64 was given text that isn't base64.");
        }
    }

    [Doc(
        "Reads a whole number that isn't negative from size bytes (1 to 8) starting at offset, least significant byte first unless order is \"big\": Bytes.uint(data, 4, 2) is data[4] + data[5] * 256."
    )]
    public static decimal Uint(byte[] bytes, int offset, int size, string order = "little") =>
        Read(bytes, offset, size, order, "uint");

    [Doc(
        "Reads a whole number that may be negative (two's complement) from size bytes (1 to 8) starting at offset, least significant byte first unless order is \"big\"."
    )]
    public static decimal Int(byte[] bytes, int offset, int size, string order = "little")
    {
        decimal value = Read(bytes, offset, size, order, "int");
        decimal half = (decimal)Math.Pow(2, size * 8 - 1);
        return value >= half ? value - half * 2 : value;
    }

    [Doc(
        "Returns size bytes (1 to 8) holding a whole number, least significant byte first unless order is \"big\". A negative number is written in two's complement: Bytes.fromInt(-1, 2) is [255, 255]."
    )]
    public static byte[] FromInt(decimal value, int size, string order = "little")
    {
        CheckSize(size, "fromInt");
        bool big = BigEndian(order);
        decimal range = (decimal)Math.Pow(2, size * 8);
        if (value != decimal.Truncate(value) || value < -range / 2 || value >= range)
            throw new ScriptError(
                $"Bytes.fromInt can't write {value} in {size} byte{(size == 1 ? "" : "s")}: it must be a whole number from {-range / 2} to {range - 1}."
            );

        ulong bits = value < 0 ? unchecked((ulong)(long)value) : (ulong)value;
        byte[] bytes = new byte[size];
        for (int i = 0; i < size; i++)
            bytes[big ? size - 1 - i : i] = (byte)(bits >> (8 * i));
        return bytes;
    }

    [Doc(
        "Returns the position of the first place at or after start where the pattern (a list of bytes, or text read as latin1) appears, or -1: Bytes.find(data, \"PK\") finds a zip header."
    )]
    public static int Find(byte[] bytes, object pattern, int start = 0)
    {
        byte[] wanted = pattern switch
        {
            string text => EncodingOf("latin1").GetBytes(text),
            IEnumerable<object?> items => items.Select(ByteOf).ToArray(),
            _ => throw new ScriptError("Bytes.find needs a list of bytes or a string to look for."),
        };
        if (start < 0)
            start = Math.Max(0, start + bytes.Length);
        if (start > bytes.Length)
            return -1;
        int at = bytes.AsSpan(start).IndexOf(wanted);
        return at < 0 ? -1 : at + start;
    }

    [Doc(
        "Returns the CRC-32 of the bytes, the checksum zip, gzip and PNG use, as a whole number from 0 to 4294967295."
    )]
    public static long Crc32(byte[] bytes)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in bytes)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFF;
    }

    private static readonly uint[] CrcTable = Enumerable
        .Range(0, 256)
        .Select(n =>
        {
            uint c = (uint)n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) == 1 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            return c;
        })
        .ToArray();

    private static decimal Read(byte[] bytes, int offset, int size, string order, string name)
    {
        CheckSize(size, name);
        bool big = BigEndian(order);
        if (offset < 0)
            offset += bytes.Length;
        if (offset < 0 || offset + size > bytes.Length)
            throw new ScriptError(
                $"Bytes.{name} can't read {size} byte{(size == 1 ? "" : "s")} at {offset}: there are {bytes.Length}."
            );

        ulong value = 0;
        for (int i = 0; i < size; i++)
            value |= (ulong)bytes[offset + (big ? size - 1 - i : i)] << (8 * i);
        return value;
    }

    private static void CheckSize(int size, string name)
    {
        if (size is < 1 or > 8)
            throw new ScriptError($"Bytes.{name} reads and writes 1 to 8 bytes, not {size}.");
    }

    private static bool BigEndian(string order) =>
        order.ToLowerInvariant() switch
        {
            "little" => false,
            "big" => true,
            _ => throw new ScriptError(
                $"The byte order must be \"little\" or \"big\", not \"{order}\"."
            ),
        };

    internal static byte ByteOf(object? item) =>
        item switch
        {
            decimal d when d == decimal.Truncate(d) && d is >= 0 and <= 255 => (byte)d,
            double d when d == Math.Floor(d) && d is >= 0 and <= 255 => (byte)d,
            _ => throw new ScriptError($"A byte must be a whole number from 0 to 255, not {item}."),
        };

    /// <summary>An encoding by the names scripts use, with no byte order mark when writing.</summary>
    internal static Encoding EncodingOf(string name) =>
        name.ToLowerInvariant().Replace("_", "-") switch
        {
            "utf-8" or "utf8" => new UTF8Encoding(false),
            "latin1" or "latin-1" or "iso-8859-1" => Encoding.Latin1,
            "ascii" or "us-ascii" => Encoding.ASCII,
            "utf-16" or "utf-16le" or "utf16" => new UnicodeEncoding(false, false),
            "utf-16be" => new UnicodeEncoding(true, false),
            "utf-32" or "utf-32le" or "utf32" => new UTF32Encoding(false, false),
            _ => throw new ScriptError(
                $"Unknown encoding \"{name}\": use \"utf-8\", \"latin1\", \"ascii\", \"utf-16\", \"utf-16be\" or \"utf-32\"."
            ),
        };
}
