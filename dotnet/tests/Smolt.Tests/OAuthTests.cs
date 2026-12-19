using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Smolt.StandardLibrary;

namespace Smolt.Tests;

/// <summary>
/// OAuth grants against a local token endpoint. The authorization code tests stand in for the
/// browser and the sign-in page: they check what Smolt asks for and send the browser back.
/// </summary>
public sealed class OAuthTests : IDisposable
{
    private readonly List<Dictionary<string, string>> forms = [];
    private readonly List<string> authorizations = [];
    private readonly Func<DateTimeOffset> realNow = OAuthToken.Now;
    private readonly Action<string> realBrowser = OAuthModule.OpenBrowser;
    private readonly WebServer server;
    private DateTimeOffset now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
    private int issued;

    /// <summary>The code challenge the sign-in page was given, which the code must be redeemed with.</summary>
    private string? challenge;

    public OAuthTests()
    {
        OAuthToken.Now = () => now;
        server = WebServer.Start(app =>
        {
            app.MapPost("/token", async (HttpContext context) =>
            {
                IFormCollection form = await context.Request.ReadFormAsync();
                Dictionary<string, string> fields = form.ToDictionary(
                    f => f.Key,
                    f => f.Value.ToString()
                );
                lock (forms)
                {
                    forms.Add(fields);
                    authorizations.Add(context.Request.Headers.Authorization.ToString());
                }

                return Issue(fields, context.Request.Headers.Authorization.ToString());
            });
            app.MapPost("/broken", () =>
                Results.Text("<html>oops</html>", "text/html", statusCode: 500)
            );
            // Moves the clock on two hours, past any token's expiry.
            app.MapPost("/advance", () =>
            {
                now = now.AddHours(2);
                return Results.Ok();
            });
            app.MapGet("/api", (HttpContext context) =>
                Results.Text(context.Request.Headers.Authorization.ToString())
            );
        });
    }

    public void Dispose()
    {
        OAuthToken.Now = realNow;
        OAuthModule.OpenBrowser = realBrowser;
        server.Dispose();
    }

    private IResult Issue(Dictionary<string, string> form, string authorization)
    {
        int number = Interlocked.Increment(ref issued);
        bool basicOk =
            authorization
            == "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("app:s3cret"));
        switch (form.GetValueOrDefault("grant_type"))
        {
            case "client_credentials"
                when form.GetValueOrDefault("client_secret") == "s3cret" || basicOk:
                return Results.Json(
                    new
                    {
                        access_token = $"cc-{number}",
                        token_type = "Bearer",
                        expires_in = 3600,
                    }
                );
            case "client_credentials":
                return Results.Json(
                    new { error = "invalid_client", error_description = "Bad secret" },
                    statusCode: 401
                );
            case "password"
                when form.GetValueOrDefault("username") == "ada"
                    && form.GetValueOrDefault("password") == "pw":
                return Results.Json(
                    new
                    {
                        access_token = $"pw-{number}",
                        refresh_token = "refresh-pw",
                        expires_in = 60,
                    }
                );
            case "authorization_code"
                when form.GetValueOrDefault("code") == "the-code"
                    && challenge == Challenge(form.GetValueOrDefault("code_verifier") ?? ""):
                return Results.Json(
                    new
                    {
                        access_token = $"ac-{number}",
                        refresh_token = "refresh-ac",
                        expires_in = "60",
                    }
                );
            case "refresh_token":
                return Results.Json(new { access_token = $"refreshed-{number}", expires_in = 60 });
            default:
                return Results.Json(new { error = "invalid_grant" }, statusCode: 400);
        }
    }

    private static string Challenge(string verifier) =>
        Convert
            .ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private RunResult Run(string source) =>
        SmoltRunner.RunOnce($"let server = \"{server.Url}\";\n" + source.Replace("\r\n", "\n"));

    private RunResult Run(string source, ScriptHttp? http)
    {
        SmoltRunner runner = new();
        runner.Smolt.Http = http;
        return runner.Run($"let server = \"{server.Url}\";\n" + source);
    }

    private const string ClientCredentials =
        "print(OAuth.clientCredentials(server + \"/token\", \"app\", \"s3cret\").accessToken)";

    [Fact]
    public void Without_an_http_policy_a_token_request_is_refused()
    {
        RunResult result = Run(ClientCredentials, http: null);

        Assert.Contains("SmoltLang.Http", result.Errors);
        Assert.Empty(forms);
    }

    [Fact]
    public void The_token_endpoint_must_be_among_the_allowed_urls()
    {
        ScriptHttp http = new() { Urls = [server.Url + "/api"], Methods = ["GET", "POST"] };

        Assert.Contains(
            "This script may not send requests to",
            Run(ClientCredentials, http).Errors
        );
        Assert.Empty(forms);
    }

    [Fact]
    public void The_token_request_needs_post_allowed()
    {
        ScriptHttp http = new() { Urls = [server.Url + "/token"] };

        Assert.Contains(
            "This script may not send POST requests.",
            Run(ClientCredentials, http).Errors
        );
        Assert.Empty(forms);
    }

    [Fact]
    public void A_policy_allowing_the_token_endpoint_and_post_gets_a_token()
    {
        ScriptHttp http = new() { Urls = [server.Url + "/token"], Methods = ["POST"] };

        RunResult result = Run(ClientCredentials, http);

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["cc-1"], result.Output);
    }

    private string[] Output(string source)
    {
        RunResult result = Run(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    /// <summary>Signs in as the browser would: checks the sign-in URL, then goes to the redirect with a code.</summary>
    private void SignInWith(Func<Dictionary<string, string>, string> reply) =>
        OAuthModule.OpenBrowser = url =>
            Task.Run(async () =>
            {
                var query = HttpUtility.ParseQueryString(new Uri(url).Query);
                Dictionary<string, string> asked = query
                    .AllKeys.OfType<string>()
                    .ToDictionary(k => k, k => query[k] ?? "");
                challenge = asked["code_challenge"];
                using HttpClient browser = new();
                await browser.GetStringAsync(asked["redirect_uri"] + "?" + reply(asked));
            });

    [Fact]
    public void Client_credentials_get_a_token()
    {
        Assert.Equal(
            ["cc-1", (now.ToUnixTimeSeconds() + 3600).ToString(), "<OAuthToken>", "object"],
            Output(
                """
                let token = OAuth.clientCredentials(server + "/token", "app", "s3cret", Map([["scopes", ["read", "write"]]]));
                print(token.accessToken);
                print(token.expiresAt);
                print(token);
                print(type(token));
                """
            )
        );

        Dictionary<string, string> form = Assert.Single(forms);
        Assert.Equal("client_credentials", form["grant_type"]);
        Assert.Equal("app", form["client_id"]);
        Assert.Equal("s3cret", form["client_secret"]);
        Assert.Equal("read write", form["scope"]);
    }

    [Fact]
    public void Basic_auth_sends_the_client_in_a_header()
    {
        Assert.Equal(
            ["cc-1"],
            Output(
                """
                print(OAuth.clientCredentials(server + "/token", "app", "s3cret", Map([["auth", "basic"], ["params", Map([["audience", "api"]])]])).accessToken);
                """
            )
        );

        Assert.DoesNotContain("client_secret", forms[0].Keys);
        Assert.Equal("api", forms[0]["audience"]);
        Assert.StartsWith("Basic ", authorizations[0]);
    }

    [Fact]
    public void A_refused_request_is_an_error_naming_the_reason()
    {
        Assert.Equal(
            ["The token request failed with 401: invalid_client (Bad secret)."],
            Output(
                """
                try { OAuth.clientCredentials(server + "/token", "app", "wrong"); } catch (e) { print(e); }
                """
            )
        );
        Assert.Contains(
            "The token endpoint replied with 500 and not JSON: <html>oops</html>",
            Run("""OAuth.clientCredentials(server + "/broken", "app", "s3cret");""").Errors
        );
    }

    [Fact]
    public void The_password_grant_gets_a_token_that_http_sends()
    {
        Assert.Equal(
            ["Bearer pw-1"],
            Output(
                """
                let token = OAuth.password(server + "/token", "app", "ada", "pw", Map([["secret", "s3cret"], ["scopes", "openid"]]));
                print(Http.get(server + "/api", Map([["token", token]])).text);
                """
            )
        );

        Assert.Equal("password", forms[0]["grant_type"]);
        Assert.Equal("ada", forms[0]["username"]);
        Assert.Equal("pw", forms[0]["password"]);
        Assert.Equal("s3cret", forms[0]["client_secret"]);
        Assert.Equal("openid", forms[0]["scope"]);
    }

    [Fact]
    public void An_expired_token_is_refreshed_with_its_refresh_token()
    {
        Assert.Equal(
            ["pw-1", "pw-1", "refreshed-2"],
            Output(
                """
                let token = OAuth.password(server + "/token", "app", "ada", "pw");
                print(token.accessToken);
                print(token.accessToken);
                Http.post(server + "/advance");
                print(token.accessToken);
                """
            )
        );

        Assert.Equal("refresh_token", forms[^1]["grant_type"]);
        Assert.Equal("refresh-pw", forms[^1]["refresh_token"]);
    }

    [Fact]
    public void An_expired_client_credentials_token_is_asked_for_again()
    {
        Assert.Equal(
            ["cc-1", "Bearer cc-2", "cc-3"],
            Output(
                """
                let token = OAuth.clientCredentials(server + "/token", "app", "s3cret");
                print(token.accessToken);
                Http.post(server + "/advance");
                print(Http.get(server + "/api", Map([["token", token]])).text);
                token.refresh();
                print(token.accessToken);
                """
            )
        );
    }

    [Fact]
    public void Authorization_code_signs_in_through_the_browser_with_pkce()
    {
        Dictionary<string, string>? asked = null;
        SignInWith(query =>
        {
            asked = query;
            return $"code=the-code&state={query["state"]}";
        });

        RunResult result = Run(
            """
            let token = OAuth.authorizationCode("https://login.example.com/authorize?tenant=x", server + "/token", "app", Map([["scopes", ["openid", "profile"]], ["timeout", 10]]));
            print(token.accessToken);
            print(token.expiresAt);
            """
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.StartsWith(
            "Opening the browser to sign in. If it doesn't open, go to https://login.example.com/authorize?tenant=x&response_type=code",
            result.Output[0]
        );
        Assert.Equal(["ac-1", (now.ToUnixTimeSeconds() + 60).ToString()], result.Output[1..]);

        Assert.NotNull(asked);
        Assert.Equal("code", asked!["response_type"]);
        Assert.Equal("app", asked["client_id"]);
        Assert.Equal("openid profile", asked["scope"]);
        Assert.Equal("S256", asked["code_challenge_method"]);
        Assert.Matches(@"^http://127\.0\.0\.1:\d+/callback$", asked["redirect_uri"]);

        Dictionary<string, string> form = Assert.Single(forms);
        Assert.Equal("authorization_code", form["grant_type"]);
        Assert.Equal(asked["redirect_uri"], form["redirect_uri"]);
        Assert.DoesNotContain("scope", form.Keys);
    }

    [Fact]
    public void Authorization_code_can_come_back_to_a_chosen_redirect()
    {
        int port = FreePort();
        string? redirect = null;
        SignInWith(query =>
        {
            redirect = query["redirect_uri"];
            return $"code=the-code&state={query["state"]}";
        });

        Assert.Equal(
            ["ac-1"],
            Output(
                    $$"""
                    let options = Map([["redirectUri", "http://localhost:{{port}}/signed-in"], ["timeout", 10]]);
                    print(OAuth.authorizationCode("https://login.example.com/authorize", server + "/token", "app", options).accessToken);
                    """
                )
                .Skip(1)
        );
        Assert.Equal($"http://localhost:{port}/signed-in", redirect);
    }

    [Fact]
    public void A_refused_sign_in_is_an_error()
    {
        SignInWith(query =>
            $"error=access_denied&error_description=No+thanks&state={query["state"]}"
        );

        Assert.Contains(
            "Sign-in failed: access_denied (No thanks).",
            Run(
                """OAuth.authorizationCode("https://login.example.com/authorize", server + "/token", "app", Map([["timeout", 10]]));"""
            ).Errors
        );
    }

    [Fact]
    public void A_reply_for_another_request_is_refused()
    {
        SignInWith(_ => "code=the-code&state=someone-else");

        Assert.Contains(
            "Sign-in failed: the reply was for a different request.",
            Run(
                """OAuth.authorizationCode("https://login.example.com/authorize", server + "/token", "app", Map([["timeout", 10]]));"""
            ).Errors
        );
    }

    [Fact]
    public void Nobody_signing_in_times_out()
    {
        OAuthModule.OpenBrowser = _ => { };

        Assert.Contains(
            "Nobody signed in within 0.3 seconds.",
            Run(
                """OAuth.authorizationCode("https://login.example.com/authorize", server + "/token", "app", Map([["timeout", 0.3]]));"""
            ).Errors
        );
    }

    [Fact]
    public void Unknown_options_are_errors()
    {
        Assert.Contains(
            "OAuth has no option \"scope\" here.",
            Run(
                """OAuth.clientCredentials(server + "/token", "app", "s3cret", Map([["scope", "x"]]));"""
            ).Errors
        );
    }

    private List<string> RecordOpened()
    {
        List<string> opened = [];
        OAuthModule.OpenBrowser = url =>
        {
            lock (opened)
                opened.Add(url);
        };
        return opened;
    }

    /// <summary>
    /// A sign-in whose redirect port this test holds: had Smolt started listening before
    /// checking, it would fail on the port instead.
    /// </summary>
    private RunResult SignInHeld(string authorizeUrl, ScriptHttp? http, out List<string> opened)
    {
        opened = RecordOpened();
        TcpListener held = new(IPAddress.Loopback, 0);
        held.Start();
        try
        {
            int port = ((IPEndPoint)held.LocalEndpoint).Port;
            return Run(
                $$"""
                let options = { redirectUri: "http://127.0.0.1:{{port}}/callback", timeout: 1 }
                OAuth.authorizationCode("{{authorizeUrl}}", server + "/token", "app", options)
                """,
                http
            );
        }
        finally
        {
            held.Stop();
        }
    }

    [Fact]
    public void Without_an_http_policy_sign_in_opens_nothing()
    {
        RunResult result = SignInHeld(
            "https://login.example.com/authorize",
            http: null,
            out List<string> opened
        );

        Assert.Contains("SmoltLang.Http", result.Errors);
        Assert.Empty(opened);
    }

    [Fact]
    public void A_sign_in_page_the_policy_doesnt_allow_is_never_opened()
    {
        ScriptHttp http = new() { Urls = [server.Url + "/token"], Methods = ["GET", "POST"] };

        RunResult result = SignInHeld(
            "https://login.example.com/authorize",
            http,
            out List<string> opened
        );

        Assert.Contains(
            "This script may not send requests to 'https://login.example.com/authorize'.",
            result.Errors
        );
        Assert.Empty(opened);
    }

    [Theory]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("calc:")]
    [InlineData("login.example.com/authorize")]
    public void A_sign_in_page_that_isnt_a_web_address_is_never_opened(string authorizeUrl)
    {
        RunResult result = SignInHeld(
            authorizeUrl,
            ScriptHttp.Unrestricted,
            out List<string> opened
        );

        Assert.Contains("isn't a full http or https URL", result.Errors);
        Assert.Empty(opened);
    }

    [Fact]
    public void A_token_url_that_isnt_a_web_address_is_refused_before_signing_in()
    {
        List<string> opened = RecordOpened();

        RunResult result = Run(
            """OAuth.authorizationCode("https://login.example.com/a", "ftp://example.com/token", "app", { timeout: 1 })""",
            ScriptHttp.Unrestricted
        );

        Assert.Contains("'ftp://example.com/token' isn't a full http or https URL.", result.Errors);
        Assert.Empty(opened);
    }

    [Fact]
    public void A_token_url_that_isnt_a_web_address_is_refused()
    {
        RunResult result = Run(
            """OAuth.clientCredentials("ftp://example.com/token", "app", "s3cret")""",
            ScriptHttp.Unrestricted
        );

        Assert.Contains("'ftp://example.com/token' isn't a full http or https URL.", result.Errors);
    }

    private static int FreePort()
    {
        TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
