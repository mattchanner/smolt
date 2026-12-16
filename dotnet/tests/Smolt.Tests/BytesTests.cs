namespace Smolt.Tests;

/// <summary>The Bytes and Compress modules, and reading and writing files as bytes.</summary>
public sealed class BytesTests : IDisposable
{
    private readonly string folder = Path.Combine(
        Path.GetTempPath(),
        "smolt-bytes-" + Guid.NewGuid().ToString("N")
    );

    public BytesTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private SmoltRunner Runner()
    {
        SmoltRunner runner = new();
        runner.Smolt.BaseDirectory = folder;
        return runner;
    }

    private string[] Output(string source)
    {
        RunResult result = Runner().Run(source);
        Assert.False(result.HasError, result.Errors);
        return result.Output;
    }

    private static string Error(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.True(result.HasError || result.HasRuntimeError, "expected an error");
        return result.Errors;
    }

    [Theory]
    [InlineData("Bytes.fromText(\"hé\")", "[104, 195, 169]")]
    [InlineData("Bytes.fromText(\"hé\", \"latin1\")", "[104, 233]")]
    [InlineData("Bytes.fromText(\"A\", \"utf-16be\")", "[0, 65]")]
    [InlineData("Bytes.toText([104, 195, 169])", "hé")]
    [InlineData("Bytes.toText([104, 233], \"latin1\")", "hé")]
    [InlineData("Bytes.toText([0, 65], \"UTF_16BE\")", "A")]
    public void Text_converts_to_and_from_bytes(string expression, string expected)
    {
        Assert.Equal([expected], Output($"print({expression})"));
    }

    [Theory]
    [InlineData("Bytes.hex([120, 156, 1])", "789c01")]
    [InlineData("Bytes.hex([120, 156], \" \")", "78 9c")]
    [InlineData("Bytes.fromHex(\"78 9C\\n0a:ff\")", "[120, 156, 10, 255]")]
    [InlineData("Bytes.base64([104, 105])", "aGk=")]
    [InlineData("Bytes.fromBase64(\"aGk=\")", "[104, 105]")]
    public void Bytes_convert_to_and_from_hex_and_base64(string expression, string expected)
    {
        Assert.Equal([expected], Output($"print({expression})"));
    }

    [Theory]
    [InlineData("Bytes.uint(data, 0, 2)", "513")]
    [InlineData("Bytes.uint(data, 0, 2, \"big\")", "258")]
    [InlineData("Bytes.uint(data, 4, 4)", "4294967295")]
    [InlineData("Bytes.int(data, 4, 4)", "-1")]
    [InlineData("Bytes.int(data, 4, 2, \"big\")", "-1")]
    [InlineData("Bytes.uint(data, -2, 1)", "255")]
    [InlineData("Bytes.uint(data, 0, 8)", "18446744069481890305")]
    [InlineData("Bytes.fromInt(-1, 2)", "[255, 255]")]
    [InlineData("Bytes.fromInt(0x1234, 2, \"big\")", "[18, 52]")]
    [InlineData("Bytes.fromInt(54, 4)", "[54, 0, 0, 0]")]
    public void Whole_numbers_are_read_and_written(string expression, string expected)
    {
        Assert.Equal(
            [expected],
            Output($"let data = [1, 2, 3, 4, 255, 255, 255, 255]\nprint({expression})")
        );
    }

    [Theory]
    [InlineData("Bytes.uint([1, 2], 1, 2)", "Bytes.uint can't read 2 bytes at 1: there are 2.")]
    [InlineData("Bytes.uint([1, 2], 0, 9)", "1 to 8 bytes, not 9")]
    [InlineData("Bytes.uint([1, 2], 0, 2, \"middle\")", "\"little\" or \"big\"")]
    [InlineData("Bytes.fromInt(256, 1)", "can't write 256 in 1 byte")]
    [InlineData("Bytes.fromHex(\"abc\")", "an odd number")]
    [InlineData("Bytes.fromBase64(\"!!\")", "isn't base64")]
    [InlineData("Bytes.toText([1], \"ebcdic\")", "Unknown encoding \"ebcdic\"")]
    [InlineData("Bytes.hex([256])", "must be a whole number")]
    public void Bad_arguments_are_errors(string expression, string message)
    {
        Assert.Contains(message, Error($"print({expression})"));
    }

    [Fact]
    public void Find_looks_for_bytes_or_latin1_text()
    {
        Assert.Equal(
            ["2", "5", "-1", "-1"],
            Output(
                """
                let data = Bytes.fromText("xxPKyyPK", "latin1")
                print(Bytes.find(data, "PK"))
                print(Bytes.find(data, [121, 80], 3))
                print(Bytes.find(data, "zz"))
                print(Bytes.find(data, "PK", 9))
                """
            )
        );
    }

    [Fact]
    public void Crc32_matches_the_standard_check_value()
    {
        Assert.Equal(["3421780262"], Output("print(Bytes.crc32(Bytes.fromText(\"123456789\")))"));
    }

    [Theory]
    [InlineData("gzip")]
    [InlineData("zlib")]
    [InlineData("deflate")]
    [InlineData("brotli")]
    public void Compress_round_trips_each_format(string format)
    {
        Assert.Equal(
            ["true", "hello hello hello hello"],
            Output(
                $"""
                let data = Bytes.fromText("hello hello hello hello")
                let packed = Compress.compress(data, "{format}")
                print(packed.count < data.count + 20)
                print(Bytes.toText(Compress.decompress(packed, "{format}")))
                """
            )
        );
    }

    [Fact]
    public void Zlib_data_starts_with_its_header()
    {
        Assert.Equal(
            ["[120, 156]"],
            Output("print(Compress.compress([1, 2, 3], \"zlib\").slice(0, 2))")
        );
    }

    [Fact]
    public void Data_that_isnt_compressed_is_an_error()
    {
        Assert.Contains("The data isn't valid gzip", Error("Compress.decompress([1, 2, 3])"));
        Assert.Contains("Unknown format \"zip\"", Error("Compress.compress([1], \"zip\")"));
    }

    [Fact]
    public void Decompressing_counts_against_a_memory_limit()
    {
        // 4 MB that compresses to a few kilobytes, made before the limit is set.
        SmoltLang smolt = new(TextWriter.Null, TextWriter.Null);
        smolt.Run("let packed = Compress.compress([0].repeat(4000000))");
        Assert.False(smolt.HasError);

        smolt.MaxMemory = 20_000_000;
        smolt.Run("let data = Compress.decompress(packed)");

        Assert.StartsWith("The script used more than", smolt.Diagnostics.Single().Message);
    }

    [Fact]
    public void Files_are_read_written_and_appended_as_bytes()
    {
        Assert.Equal(
            ["[0, 1, 255, 7]"],
            Output(
                """
                File.writeBytes("data.bin", [0, 1, 255])
                File.appendBytes("data.bin", [7])
                print(File.readBytes("data.bin"))
                """
            )
        );
        Assert.Equal([0, 1, 255, 7], File.ReadAllBytes(Path.Combine(folder, "data.bin")));
    }

    [Fact]
    public void Writing_something_that_isnt_a_byte_is_an_error()
    {
        RunResult result = Runner().Run("File.writeBytes(\"x.bin\", [300])");
        Assert.True(result.HasRuntimeError);
        Assert.Contains("must be a whole number", result.Errors);
    }

    [Fact]
    public void An_offset_too_big_for_a_position_says_so()
    {
        RunResult result = Runner().Run("Bytes.uint([1, 2], 2992359956, 2)");
        Assert.True(result.HasRuntimeError);
        Assert.Contains(
            "The offset must be a whole number from -2147483648 to 2147483647, not 2992359956.",
            result.Errors
        );
    }

    [Fact]
    public void An_index_too_big_for_a_position_says_so()
    {
        RunResult result = Runner().Run("[1, 2].slice(2992359956)");
        Assert.True(result.HasRuntimeError);
        Assert.Contains("from -2147483648 to 2147483647, not 2992359956", result.Errors);
    }
}
