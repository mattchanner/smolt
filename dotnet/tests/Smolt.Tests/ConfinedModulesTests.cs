using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Smolt.Tests;

/// <summary>File and Dir kept to a folder (<see cref="ScriptFiles"/>), and Http sent through the host's client to the URLs it allows (<see cref="ScriptHttp"/>; <see cref="HttpPolicyTests"/> has the rest of the policy).</summary>
public sealed class ConfinedModulesTests : IDisposable
{
    private readonly string folder = Path.Combine(
        AppContext.BaseDirectory,
        "confined-tests",
        Guid.NewGuid().ToString("N")
    );

    private readonly WebServer server;

    public ConfinedModulesTests()
    {
        Directory.CreateDirectory(Path.Combine(folder, "data"));
        File.WriteAllText(Path.Combine(folder, "data", "in.txt"), "inside");
        File.WriteAllText(Path.Combine(folder, "secret.txt"), "outside");
        server = WebServer.Start(app =>
        {
            app.MapGet("/hello", () => "hello");
            app.MapGet("/private", () => "private");
            app.MapGet("/away", () => Results.Redirect("/private"));
        });
    }

    public void Dispose()
    {
        server.Dispose();
        Directory.Delete(folder, recursive: true);
    }

    private RunResult Run(string source, ScriptFiles? files = null, ScriptHttp? http = null)
    {
        SmoltRunner runner = new();
        runner.Smolt.BaseDirectory = Path.Combine(folder, "data");
        runner.Smolt.Files = files;
        runner.Smolt.Http = http;
        return runner.Run($"let url = \"{server.Url}\";\n" + source);
    }

    private ScriptFiles Data(bool readOnly = false) =>
        ScriptFiles.Within(Path.Combine(folder, "data"), readOnly);

    [Fact]
    public void Files_inside_the_folder_can_be_read_and_written()
    {
        RunResult result = Run(
            """
            print(File.read("in.txt"))
            File.write("out.txt", "made")
            print(Dir.list("."))
            """,
            Data()
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["inside", "[\"in.txt\", \"out.txt\"]"], result.Output);
    }

    [Theory]
    [InlineData("File.read(\"../secret.txt\")")]
    [InlineData("File.exists(\"../secret.txt\")")]
    [InlineData("Dir.list(\"..\")")]
    [InlineData("File.copy(\"in.txt\", \"../copy.txt\")")]
    [InlineData("File.write(\"../made.txt\", \"x\")")]
    public void A_path_outside_the_folder_is_refused(string call)
    {
        RunResult result = Run(call, Data());

        Assert.True(result.HasRuntimeError);
        Assert.Contains("is outside the folder this script may use.", result.Errors);
        Assert.False(File.Exists(Path.Combine(folder, "copy.txt")));
        Assert.False(File.Exists(Path.Combine(folder, "made.txt")));
    }

    [Theory]
    [InlineData("File.write(\"in.txt\", \"x\")")]
    [InlineData("File.append(\"in.txt\", \"x\")")]
    [InlineData("File.delete(\"in.txt\")")]
    [InlineData("File.move(\"in.txt\", \"moved.txt\")")]
    [InlineData("File.copy(\"in.txt\", \"copy.txt\")")]
    [InlineData("Dir.create(\"sub\")")]
    public void A_read_only_script_may_not_change_files(string call)
    {
        RunResult result = Run(call, Data(readOnly: true));

        Assert.True(result.HasRuntimeError);
        Assert.Contains("this script may only read files.", result.Errors);
        Assert.Equal("inside", File.ReadAllText(Path.Combine(folder, "data", "in.txt")));
    }

    [Fact]
    public void A_read_only_script_may_still_read()
    {
        RunResult result = Run("print(File.read(\"in.txt\"))", Data(readOnly: true));

        Assert.Equal(["inside"], result.Output);
    }

    [Fact]
    public void A_confined_script_may_not_make_a_temporary_file_outside_its_folder()
    {
        RunResult result = Run("File.temp()", Data());

        Assert.True(result.HasRuntimeError);
        Assert.Contains("is outside the folder this script may use.", result.Errors);
    }

    [Fact]
    public void Without_a_policy_any_path_is_reachable()
    {
        RunResult result = Run("print(File.read(\"../secret.txt\"))");

        Assert.Equal(["outside"], result.Output);
    }

    [Fact]
    public void An_allowed_url_is_sent_to()
    {
        RunResult result = Run(
            "print(Http.get(url + \"/hello\").text)",
            http: new ScriptHttp(allow: uri => uri.AbsolutePath != "/private")
            {
                Urls = [ScriptHttp.Any],
            }
        );

        Assert.Equal(["hello"], result.Output);
    }

    [Fact]
    public void A_url_that_isnt_allowed_is_refused()
    {
        RunResult result = Run(
            "Http.get(url + \"/private\")",
            http: new ScriptHttp(allow: uri => uri.AbsolutePath != "/private")
            {
                Urls = [ScriptHttp.Any],
            }
        );

        Assert.Contains("This script may not send requests to", result.Errors);
    }

    [Fact]
    public void With_an_allow_list_a_redirect_comes_back_to_the_script()
    {
        RunResult result = Run(
            """
            let r = Http.get(url + "/away")
            print(r.status)
            print(r.headers["location"])
            Http.get(url + r.headers["location"])
            """,
            http: new ScriptHttp(allow: uri => uri.AbsolutePath != "/private")
            {
                Urls = [ScriptHttp.Any],
            }
        );

        Assert.Equal(["302", "/private"], result.Output);
        Assert.Contains("This script may not send requests to", result.Errors);
    }

    [Fact]
    public void A_host_client_that_redirects_somewhere_not_allowed_is_refused()
    {
        using HttpClient client = new();
        RunResult result = Run(
            "Http.get(url + \"/away\")",
            http: new ScriptHttp(client, uri => uri.AbsolutePath != "/private")
            {
                Urls = [ScriptHttp.Any],
            }
        );

        Assert.Contains("was redirected to", result.Errors);
    }

    [Fact]
    public void Requests_go_through_the_hosts_client()
    {
        using HttpClient client = new(new Answering("from the host"));
        RunResult result = Run(
            "print(Http.get(\"https://example.test/\").text)",
            http: new ScriptHttp(client) { Urls = [ScriptHttp.Any] }
        );

        Assert.Equal(["from the host"], result.Output);
    }

    private sealed class Answering(string text) : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => new(HttpStatusCode.OK) { Content = new StringContent(text), RequestMessage = request };

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => Task.FromResult(Send(request, cancellationToken));
    }
}
