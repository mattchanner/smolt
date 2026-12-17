namespace Smolt.Tests;

/// <summary>The Hash module, and Random.uuid and Random.bytes.</summary>
public class HashTests
{
    private static string[] Output(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private static string Error(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.True(result.HasRuntimeError, "expected a runtime error");
        return result.Errors;
    }

    [Fact]
    public void Hashes_of_text_are_hex()
    {
        Assert.Equal(
            [
                "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824",
                "aaf4c61ddcc5e8a2dabede0f3b482cd9aea9434d",
                "5d41402abc4b2a76b9719d911017c592",
            ],
            Output(
                """
                print(Hash.sha256("hello"))
                print(Hash.sha1("hello"))
                print(Hash.md5("hello"))
                """
            )
        );
    }

    [Fact]
    public void Bytes_hash_as_the_same_text_does()
    {
        Assert.Equal(
            ["true"],
            Output("""print(Hash.sha256(Bytes.fromText("hello")) == Hash.sha256("hello"))""")
        );
    }

    [Fact]
    public void A_hash_may_be_written_as_base64_or_bytes()
    {
        Assert.Equal(
            ["LPJNul+wow4m6DsqxbninhsWHlwfp0JecwQzYpOLmCQ=", "32", "44"],
            Output(
                """
                print(Hash.sha256("hello", "base64"))
                print(Hash.sha256("hello", "bytes").count)
                print(Hash.sha256("hello", "bytes")[0])
                """
            )
        );
    }

    [Fact]
    public void Longer_hashes()
    {
        Assert.Equal(
            ["96", "128"],
            Output(
                """
                print(Hash.sha384("x").length)
                print(Hash.sha512("x").length)
                """
            )
        );
    }

    [Fact]
    public void Hmac_signs_data_with_a_key()
    {
        // RFC 4231, test case 2.
        Assert.Equal(
            ["5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843"],
            Output("""print(Hash.hmac("sha256", "Jefe", "what do ya want for nothing?"))""")
        );
    }

    [Fact]
    public void An_unknown_algorithm_is_an_error()
    {
        Assert.Contains(
            "There's no hash called \"sha3\". Use one of sha256, sha384, sha512, sha1, md5.",
            Error("""Hash.hmac("sha3", "k", "d")""")
        );
    }

    [Fact]
    public void An_unknown_form_is_an_error()
    {
        Assert.Contains(
            "A hash is written as \"hex\", \"base64\" or \"bytes\", not \"text\".",
            Error("""Hash.md5("a", "text")""")
        );
    }

    [Fact]
    public void Data_must_be_text_or_bytes()
    {
        Assert.Contains(
            "The data must be text or a list of bytes, not 5.",
            Error("Hash.sha256(5)")
        );
        Assert.Contains("A byte must be a whole number", Error("Hash.sha256([300])"));
    }

    [Fact]
    public void Same_compares_secrets()
    {
        Assert.Equal(
            ["true", "false", "false"],
            Output(
                """
                let sig = Hash.hmac("sha256", "k", "body")
                print(Hash.same(sig, Hash.hmac("sha256", "k", "body")))
                print(Hash.same(sig, Hash.hmac("sha256", "k", "other")))
                print(Hash.same("a", "ab"))
                """
            )
        );
    }

    [Fact]
    public void Uuids_are_new_each_time()
    {
        string[] output = Output(
            """
            let a = Random.uuid()
            print(a)
            print(a == Random.uuid())
            """
        );
        Assert.Matches(
            "^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$",
            output[0]
        );
        Assert.Equal("false", output[1]);
    }

    [Fact]
    public void Random_bytes_are_a_list_of_that_many_bytes()
    {
        Assert.Equal(
            ["16", "true", "0"],
            Output(
                """
                let key = Random.bytes(16)
                print(key.count)
                print(key.all(b => b >= 0 and b <= 255))
                print(Random.bytes(0).count)
                """
            )
        );
        Assert.Contains("The count must be from 0 to 1048576, not -1.", Error("Random.bytes(-1)"));
    }

    [Fact]
    public void Hash_is_safe_for_untrusted_scripts()
    {
        Assert.Contains("Hash", Smolt.Runtime.Builtins.Safe);
    }
}
