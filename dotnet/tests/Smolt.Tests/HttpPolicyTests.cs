using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Smolt.Tests;

/// <summary>
/// What a host's <see cref="ScriptHttp"/> lets a script's Http send: no requests without one,
/// and with one only its URLs, methods and headers, within its sizes.
/// </summary>
public sealed class HttpPolicyTests : IDisposable
{
    private readonly WebServer server;

    // Requests that reached /seen, which header injection must never send.
    private int seen;

    public HttpPolicyTests() =>
        server = WebServer.Start(app =>
        {
            app.MapGet("/hello", () => "hello");
            app.MapGet("/orders", () => "orders");
            app.MapGet("/orders/{id}", (string id) => "order " + id);
            app.MapGet("/orders-admin", () => "admin");
            app.MapGet("/private", () => "private");
            app.MapGet("/away", () => Results.Redirect("/private"));
            app.Map("/echo", (HttpContext context) => context.Request.Method);
            app.Map("/seen", () =>
            {
                Interlocked.Increment(ref seen);
                return "seen";
            });
            app.MapGet("/set-cookie", (HttpContext context) =>
            {
                context.Response.Cookies.Append("session", "abc");
                return "set";
            });
            app.MapGet("/cookie", (HttpContext context) =>
                context.Request.Headers.Cookie.ToString()
            );
            app.MapGet("/big", () => Results.Text(new string('x', 10_000)));
            // Sends a little at a time and then waits: a limit must not wait for the end.
            app.MapGet("/stream", async (HttpContext context) =>
            {
                byte[] chunk = new byte[1000];
                for (int i = 0; i < 5; i++)
                {
                    await context.Response.Body.WriteAsync(chunk, context.RequestAborted);
                    await context.Response.Body.FlushAsync(context.RequestAborted);
                }

                await Task.Delay(10_000, context.RequestAborted);
            });
        });

    public void Dispose() => server.Dispose();

    private RunResult Run(string source, ScriptHttp? http)
    {
        SmoltRunner runner = new();
        runner.Smolt.Http = http;
        return runner.Run($"let url = \"{server.Url}\";\n" + source);
    }

    private string[] Output(string source, ScriptHttp? http)
    {
        RunResult result = Run(source, http);
        Assert.False(result.HasError, result.Errors);
        return result.Output;
    }

    private ScriptHttp Under(params string[] paths) =>
        new() { Urls = paths.Select(p => server.Url + p).ToList() };

    [Fact]
    public void Without_a_policy_a_request_is_refused_saying_how_the_host_allows_it()
    {
        RunResult result = Run("Http.get(url + \"/hello\")", http: null);

        Assert.True(result.HasRuntimeError);
        Assert.Contains("SmoltLang.Http", result.Errors);
    }

    [Fact]
    public void A_refused_request_is_an_error_of_kind_refused()
    {
        Assert.Equal(
            ["refused"],
            Output(
                """
                try {
                    Http.get(url + "/hello")
                } catch (e) {
                    print(e.kind)
                }
                """,
                http: null
            )
        );
    }

    [Fact]
    public void Without_a_policy_http_all_sends_nothing()
    {
        RunResult result = Run("Http.all([url + \"/hello\"])", http: null);

        Assert.Contains("SmoltLang.Http", result.Errors);
    }

    [Fact]
    public void A_policy_with_no_urls_allows_none()
    {
        RunResult result = Run("Http.get(url + \"/hello\")", new ScriptHttp());

        Assert.Contains("This script may not send requests to", result.Errors);
    }

    [Theory]
    [InlineData("/orders")]
    [InlineData("/orders/1")]
    [InlineData("/orders?page=2")]
    [InlineData("/orders#top")]
    public void A_url_under_an_allowed_prefix_is_sent(string path)
    {
        RunResult result = Run($"print(Http.get(url + \"{path}\").ok)", Under("/orders"));

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["true"], result.Output);
    }

    [Theory]
    [InlineData("/orders-admin")]
    [InlineData("/order")]
    [InlineData("/hello")]
    [InlineData("/orders/../private")]
    public void A_url_outside_the_allowed_prefixes_is_refused(string path)
    {
        RunResult result = Run($"Http.get(url + \"{path}\")", Under("/orders"));

        Assert.Contains("This script may not send requests to", result.Errors);
    }

    [Fact]
    public void A_prefix_ending_in_a_slash_allows_only_what_is_under_it()
    {
        Assert.Equal(
            ["order 1"],
            Output("print(Http.get(url + \"/orders/1\").text)", Under("/orders/"))
        );
        Assert.Contains(
            "This script may not send requests to",
            Run("Http.get(url + \"/orders\")", Under("/orders/")).Errors
        );
    }

    [Theory]
    [InlineData("https://api.example.com", "https://api.example.com/x", true)]
    [InlineData("https://api.example.com", "https://API.Example.com/x", true)]
    [InlineData("https://api.example.com", "https://api.example.com:443/x", true)]
    [InlineData("https://api.example.com/", "https://api.example.com", true)]
    [InlineData("https://api.example.com", "http://api.example.com/x", false)]
    [InlineData("https://api.example.com", "https://api.example.com:8443/x", false)]
    [InlineData("https://example.com", "https://evil-example.com/", false)]
    [InlineData("https://example.com", "https://api.example.com/", false)]
    [InlineData("https://example.com", "https://example.com.evil.test/", false)]
    [InlineData("https://example.com", "https://example.com@evil.test/", false)]
    [InlineData("https://example.com/orders", "https://example.com/orders/1?q=2", true)]
    [InlineData("https://example.com/orders", "https://example.com/orders-admin", false)]
    [InlineData("https://example.com/orders", "https://example.com/Orders", false)]
    [InlineData("https://example.com/orders/", "https://example.com/orders", false)]
    [InlineData("https://example.com/orders?key=1", "https://example.com/orders/2", true)]
    public void Urls_match_on_scheme_host_port_and_whole_path_segments(
        string prefix,
        string url,
        bool allowed
    )
    {
        ScriptHttp http = new() { Urls = [prefix] };

        Assert.Equal(allowed, http.AllowsUrl(new Uri(url)));
    }

    [Fact]
    public void Any_url_is_an_explicit_choice()
    {
        ScriptHttp http = new() { Urls = [ScriptHttp.Any] };

        Assert.True(http.AllowsUrl(new Uri("https://anywhere.test/at/all")));
        Assert.Equal(["hello"], Output("print(Http.get(url + \"/hello\").text)", http));
    }

    [Theory]
    [InlineData("api.example.com")]
    [InlineData("ftp://example.com/")]
    [InlineData("/orders")]
    [InlineData("https://*.example.com")]
    public void A_url_that_isnt_a_full_http_url_is_refused_when_the_policy_is_made(string prefix)
    {
        Assert.Throws<ArgumentException>(() => new ScriptHttp { Urls = [prefix] });
    }

    [Fact]
    public void Only_get_is_allowed_unless_methods_are_named()
    {
        ScriptHttp http = Under("/echo");

        Assert.Equal(["GET"], Output("print(Http.get(url + \"/echo\").text)", http));
        Assert.Contains(
            "This script may not send POST requests.",
            Run("Http.post(url + \"/echo\")", http).Errors
        );
        Assert.Contains(
            "This script may not send DELETE requests.",
            Run("Http.request(\"delete\", url + \"/echo\")", http).Errors
        );
    }

    [Fact]
    public void Methods_are_matched_ignoring_case()
    {
        ScriptHttp http = new() { Urls = [server.Url + "/echo"], Methods = ["get", "post"] };

        Assert.Equal(["POST"], Output("print(Http.post(url + \"/echo\").text)", http));
    }

    [Fact]
    public void Http_all_refuses_before_sending_any()
    {
        RunResult result = Run(
            """
            Http.all([url + "/echo", { url: url + "/echo", method: "PUT" }])
            """,
            Under("/echo")
        );

        Assert.Contains("This script may not send PUT requests.", result.Errors);
    }

    [Theory]
    [InlineData("Accept", "application/json")]
    [InlineData("accept-language", "en")]
    [InlineData("User-Agent", "smolt")]
    [InlineData("If-None-Match", "\\\"v1\\\"")]
    public void The_default_headers_may_be_sent(string name, string value)
    {
        Assert.Equal(
            ["true"],
            Output(
                $$"""print(Http.get(url + "/hello", { headers: { ["{{name}}"]: "{{value}}" } }).ok)""",
                Under("/hello")
            )
        );
    }

    [Theory]
    [InlineData("X-Custom")]
    [InlineData("Cookie")]
    [InlineData("Authorization")]
    public void Other_headers_must_be_named(string name)
    {
        RunResult result = Run(
            $$"""Http.get(url + "/hello", { headers: { ["{{name}}"]: "v" } })""",
            Under("/hello")
        );

        Assert.Contains($"This script may not send the header {name}.", result.Errors);
    }

    [Fact]
    public void A_named_header_is_allowed_ignoring_case()
    {
        ScriptHttp http = new()
        {
            Urls = [server.Url + "/hello"],
            Headers = [.. ScriptHttp.DefaultHeaders, "X-Custom"],
        };

        Assert.Equal(
            ["true"],
            Output(
                "print(Http.get(url + \"/hello\", { headers: { \"x-custom\": \"1\" } }).ok)",
                http
            )
        );
    }

    [Fact]
    public void Content_type_may_be_sent_with_a_body_by_default()
    {
        ScriptHttp http = new() { Urls = [server.Url + "/echo"], Methods = ["POST"] };

        Assert.Equal(
            ["POST"],
            Output(
                "print(Http.post(url + \"/echo\", { body: \"x\", headers: { \"Content-Type\": \"text/csv\" } }).text)",
                http
            )
        );
    }

    [Theory]
    [InlineData("{ token: \"abc\" }", "token")]
    [InlineData("{ auth: [\"ada\", \"pw\"] }", "auth")]
    public void Token_and_auth_need_authorization_allowed(string options, string option)
    {
        RunResult refused = Run($"Http.get(url + \"/hello\", {options})", Under("/hello"));
        ScriptHttp allowed = new()
        {
            Urls = [server.Url + "/hello"],
            Headers = [.. ScriptHttp.DefaultHeaders, "Authorization"],
        };

        Assert.Contains(
            $"This script may not send the header Authorization, which the {option} option sets.",
            refused.Errors
        );
        Assert.Equal(["true"], Output($"print(Http.get(url + \"/hello\", {options}).ok)", allowed));
    }

    [Fact]
    public void A_request_over_the_size_limit_is_refused()
    {
        ScriptHttp http = new()
        {
            Urls = [server.Url + "/echo"],
            Methods = ["GET", "POST"],
            MaxRequestBytes = 1000,
        };

        Assert.Equal(
            ["POST"],
            Output("print(Http.post(url + \"/echo\", { body: \"small\" }).text)", http)
        );
        Assert.Contains(
            "more than the 1000 this script may send",
            Run("Http.post(url + \"/echo\", { body: \"x\".repeat(2000) })", http).Errors
        );
        Assert.Contains(
            "more than the 1000 this script may send",
            Run("Http.get(url + \"/echo\", { query: { q: \"x\".repeat(2000) } })", http).Errors
        );
    }

    [Fact]
    public void A_response_over_the_size_limit_is_refused()
    {
        ScriptHttp http = new() { Urls = [server.Url], MaxResponseBytes = 1000 };

        Assert.Equal(["hello"], Output("print(Http.get(url + \"/hello\").text)", http));
        Assert.Contains(
            "is more than the 1000 bytes this script may receive",
            Run("Http.get(url + \"/big\")", http).Errors
        );
    }

    [Fact]
    public void A_response_over_the_size_limit_is_refused_as_it_arrives()
    {
        ScriptHttp http = new() { Urls = [server.Url], MaxResponseBytes = 2500 };
        Stopwatch watch = Stopwatch.StartNew();

        RunResult result = Run("Http.get(url + \"/stream\")", http);

        Assert.Contains("is more than the 2500 bytes this script may receive", result.Errors);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Took {watch.Elapsed}.");
    }

    [Fact]
    public void The_hosts_allow_still_applies_after_the_lists()
    {
        ScriptHttp http = new(allow: uri => uri.AbsolutePath != "/private")
        {
            Urls = [ScriptHttp.Any],
        };

        Assert.Equal(["hello"], Output("print(Http.get(url + \"/hello\").text)", http));
        Assert.Contains(
            "This script may not send requests to",
            Run("Http.get(url + \"/private\")", http).Errors
        );
    }

    [Fact]
    public void With_restricted_urls_a_redirect_comes_back_to_the_script()
    {
        Assert.Equal(["302"], Output("print(Http.get(url + \"/away\").status)", Under("/away")));
    }

    [Fact]
    public void A_host_client_redirecting_outside_the_urls_is_refused()
    {
        using HttpClient client = new();
        ScriptHttp http = new(client) { Urls = [server.Url + "/away"] };

        Assert.Contains("was redirected to", Run("Http.get(url + \"/away\")", http).Errors);
    }

    [Fact]
    public void Unrestricted_allows_any_url_method_and_header()
    {
        Assert.Equal(
            ["DELETE"],
            Output(
                "print(Http.request(\"DELETE\", url + \"/echo\", { headers: { \"X-Custom\": \"1\", Cookie: \"a=b\" } }).text)",
                ScriptHttp.Unrestricted
            )
        );
    }

    [Theory]
    [InlineData("{ headers: { Accept: \"x\\r\\nAuthorization: Bearer s\" } }")]
    [InlineData("{ headers: { Accept: \"x\\nCookie: a=b\" } }")]
    [InlineData("{ headers: { [\"X-A\\r\\nX-B\"]: \"1\" } }")]
    [InlineData("{ headers: { Accept: \"a${char(0)}b\" } }")]
    [InlineData("{ body: \"x\", headers: { \"Content-Type\": \"text/plain\\r\\nX-Evil: 1\" } }")]
    [InlineData("{ body: \"x\", headers: { \"Content-Language\": \"en\\r\\nX-Evil: 1\" } }")]
    [InlineData("{ token: \"abc\\r\\nX-Evil: 1\" }")]
    public void A_header_with_a_line_break_or_control_character_is_never_sent(string options)
    {
        RunResult result = Run(
            $$"""
            try {
                Http.post(url + "/seen", {{options}})
            } catch (e) {
                print(e.kind)
                print(e.message)
            }
            """,
            ScriptHttp.Unrestricted
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal("refused", result.Output[0]);
        Assert.Contains("line break or other control character", result.Output[1]);
        Assert.Equal(0, seen);
    }

    [Fact]
    public void Cookies_a_response_sets_arent_sent_on_later_requests()
    {
        Assert.Equal(
            ["abc", "[]"],
            Output(
                """
                print(Http.get(url + "/set-cookie").cookies.session)
                print("[${Http.get(url + "/cookie").text}]")
                """,
                ScriptHttp.Unrestricted
            )
        );
        Assert.Equal(
            ["abc", "[]"],
            Output(
                """
                print(Http.get(url + "/set-cookie").cookies.session)
                print("[${Http.get(url + "/cookie").text}]")
                """,
                Under("/set-cookie", "/cookie")
            )
        );
    }

    [Theory]
    [InlineData("https://example.com/orders", "https://example.com/orders/..%2fadmin")]
    [InlineData("https://example.com/orders", "https://example.com/orders/..%2Fadmin")]
    [InlineData("https://example.com/orders", "https://example.com/orders/..%5cadmin")]
    [InlineData("https://example.com/orders", "https://example.com/orders/%252e%252e/admin")]
    [InlineData("https://example.com/orders", "https://example.com/orders/..;/admin")]
    [InlineData("https://example.com/orders/", "https://example.com/orders/a;b")]
    [InlineData("https://example.com", "https://example.com./")]
    public void Under_a_path_prefix_encoded_separators_and_semicolons_are_refused(
        string prefix,
        string url
    )
    {
        ScriptHttp http = new() { Urls = [prefix] };

        Assert.False(http.AllowsUrl(new Uri(url)));
    }

    [Fact]
    public void Under_a_whole_host_encoded_characters_are_the_servers_business()
    {
        ScriptHttp http = new() { Urls = ["https://example.com"] };

        Assert.True(http.AllowsUrl(new Uri("https://example.com/a%2fb;c")));
    }

    [Fact]
    public void Methods_and_headers_may_not_be_null()
    {
        Assert.Throws<ArgumentNullException>(() => new ScriptHttp { Methods = null! });
        Assert.Throws<ArgumentNullException>(() => new ScriptHttp { Headers = null! });
    }
}
