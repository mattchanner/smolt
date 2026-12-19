using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Smolt.Modules;

namespace Smolt.StandardLibrary;

[SmoltModule("OAuth")]
[Doc(
    """
    Getting OAuth 2.0 access tokens. Each function returns a token to give Http as the "token" option;
    it fetches a new access token by itself when the old one expires. The last argument is an optional
    map of options: "secret" (the client secret), "scopes" (a list or a space-separated string),
    "params" (a map of extra form fields, such as audience or resource) and "auth" ("basic" to send the
    client id and secret as a Basic header rather than in the form).
    """
)]
public static class OAuthModule
{
    private static readonly string[] CommonOptions = ["secret", "scopes", "params", "auth"];

    /// <summary>Opens the sign-in page; tests replace it with one that signs in without a browser.</summary>
    internal static Action<string> OpenBrowser { get; set; } =
        url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    [Doc(
        "Gets a token for the client itself, with its id and secret (the client credentials grant)."
    )]
    public static OAuthToken ClientCredentials(
        IScriptContext script,
        string tokenUrl,
        string clientId,
        string secret,
        IDictionary<string, object?>? options = null
    )
    {
        Dictionary<string, object?> settings = Checked(options, CommonOptions);
        settings["secret"] = secret;
        TokenRequest request = new(tokenUrl, clientId, settings, script);
        return request.Fetch(new() { ["grant_type"] = "client_credentials" }, regrant: true);
    }

    [Doc(
        "Gets a token for a user by sending their username and password to the token endpoint (the resource owner password grant). Give the client secret in the options if the client has one."
    )]
    public static OAuthToken Password(
        IScriptContext script,
        string tokenUrl,
        string clientId,
        string username,
        string password,
        IDictionary<string, object?>? options = null
    )
    {
        TokenRequest request = new(tokenUrl, clientId, Checked(options, CommonOptions), script);
        return request.Fetch(
            new()
            {
                ["grant_type"] = "password",
                ["username"] = username,
                ["password"] = password,
            },
            regrant: true
        );
    }

    [Doc(
        """
        Signs a user in through their browser (the authorization code grant, with PKCE), and returns their token.
        The browser comes back to a page Smolt serves on this computer, by default http://127.0.0.1 on a free port
        at /callback; give "redirectUri" in the options, such as "http://localhost:8400/callback", if the client
        allows only certain ones. "timeout" is how many seconds to wait for the user (300 if not given).
        """
    )]
    public static OAuthToken AuthorizationCode(
        IScriptContext script,
        string authorizeUrl,
        string tokenUrl,
        string clientId,
        IDictionary<string, object?>? options = null
    )
    {
        Dictionary<string, object?> settings = Checked(
            options,
            [.. CommonOptions, "redirectUri", "timeout"]
        );
        // Both addresses are checked before anything listens or opens: the browser is opened by
        // the shell, which must never be handed anything but a web page the host allows.
        TokenRequest request = new(tokenUrl, clientId, settings, script);
        Uri authorize = HttpModule.WebAddress(authorizeUrl);
        HttpModule.CheckAllowed(script, HttpMethod.Get, authorize, authorizeUrl);
        double timeout = settings.GetValueOrDefault("timeout") switch
        {
            null => 300,
            decimal seconds when seconds > 0 => (double)seconds,
            double seconds when seconds > 0 => seconds,
            var other => throw new ScriptError(
                $"The timeout must be a number of seconds above 0, not {FileModule.Printed(other)}."
            ),
        };

        using Callback callback = Callback.Listen(
            settings.GetValueOrDefault("redirectUri") switch
            {
                null => null,
                string uri => uri,
                _ => throw new ScriptError("The redirectUri must be a string."),
            }
        );
        string state = RandomText(16);
        string verifier = RandomText(32);
        string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        Dictionary<string, string> query = new()
        {
            ["response_type"] = "code",
            ["client_id"] = clientId,
            ["redirect_uri"] = callback.RedirectUri,
            ["state"] = state,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
        };
        if (request.Scopes != null)
            query["scope"] = request.Scopes;
        foreach ((string name, string value) in request.ExtraParams)
            query[name] = value;

        // The checked address, not the script's text, so the browser goes where the check looked.
        string signIn = AddQuery(authorize.AbsoluteUri, query);
        script.Output.WriteLine(
            $"Opening the browser to sign in. If it doesn't open, go to {signIn}"
        );
        script.Output.Flush();
        OpenBrowser(signIn);

        Dictionary<string, string> answer = callback.Wait(
            TimeSpan.FromSeconds(timeout),
            script.Cancellation
        );
        if (answer.TryGetValue("error", out string? error))
            throw new ScriptError(
                $"Sign-in failed: {error}{(answer.TryGetValue("error_description", out string? why) ? $" ({why})" : "")}."
            );
        if (answer.GetValueOrDefault("state") != state)
            throw new ScriptError("Sign-in failed: the reply was for a different request.");
        if (answer.GetValueOrDefault("code") is not { } code)
            throw new ScriptError("Sign-in failed: the reply had no code.");

        return request.Fetch(
            new()
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = callback.RedirectUri,
                ["code_verifier"] = verifier,
            },
            regrant: false
        );
    }

    private static Dictionary<string, object?> Checked(
        IDictionary<string, object?>? options,
        string[] allowed
    )
    {
        Dictionary<string, object?> copy = new(options ?? new Dictionary<string, object?>());
        if (copy.Keys.FirstOrDefault(k => !allowed.Contains(k)) is { } unknown)
            throw new ScriptError(
                $"OAuth has no option \"{unknown}\" here. The options are {string.Join(", ", allowed)}."
            );
        return copy;
    }

    internal static string AddQuery(string url, IEnumerable<KeyValuePair<string, string>> query)
    {
        string added = string.Join(
            "&",
            query.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}")
        );
        return url + (url.Contains('?') ? "&" : "?") + added;
    }

    private static string RandomText(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    private static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>How to ask a token endpoint for tokens: the client, its secret, scopes and extra fields.</summary>
    internal sealed class TokenRequest
    {
        private readonly string tokenUrl;
        private readonly string clientId;
        private readonly string? secret;
        private readonly bool basic;
        private readonly IScriptContext script;

        public TokenRequest(
            string tokenUrl,
            string clientId,
            Dictionary<string, object?> options,
            IScriptContext script
        )
        {
            this.tokenUrl = tokenUrl;
            this.clientId = clientId;
            this.script = script;
            HttpModule.CheckAllowed(
                script,
                HttpMethod.Post,
                HttpModule.WebAddress(tokenUrl),
                tokenUrl
            );
            secret = options.GetValueOrDefault("secret") switch
            {
                null => null,
                string text => text,
                _ => throw new ScriptError("The secret must be a string."),
            };
            Scopes = options.GetValueOrDefault("scopes") switch
            {
                null => null,
                string text => text,
                IEnumerable<object?> list => string.Join(" ", list.Select(FileModule.Printed)),
                _ => throw new ScriptError("The scopes must be a list or a string."),
            };
            ExtraParams = options.GetValueOrDefault("params") switch
            {
                null => [],
                IDictionary<string, object?> map => map.Select(p =>
                        KeyValuePair.Create(p.Key, FileModule.Printed(p.Value))
                    )
                    .ToList(),
                _ => throw new ScriptError("The params must be a map."),
            };
            basic = options.GetValueOrDefault("auth") switch
            {
                null or "post" => false,
                "basic" => true,
                var other => throw new ScriptError(
                    $"The auth option must be \"basic\" or \"post\", not {FileModule.Printed(other)}."
                ),
            };
        }

        public string? Scopes { get; }

        public List<KeyValuePair<string, string>> ExtraParams { get; }

        /// <param name="regrant">Whether the same grant can be asked for again when the token expires and there is no refresh token.</param>
        public OAuthToken Fetch(Dictionary<string, string> grant, bool regrant)
        {
            OAuthToken token = new(this, regrant ? grant : null);
            token.Update(Send(grant, includeScopes: true));
            return token;
        }

        /// <summary>Posts a grant to the token endpoint and reads the reply.</summary>
        public JsonElement Send(Dictionary<string, string> grant, bool includeScopes)
        {
            Dictionary<string, string> form = new(grant);
            if (includeScopes && Scopes != null && grant["grant_type"] != "authorization_code")
                form["scope"] = Scopes;
            foreach ((string name, string value) in ExtraParams)
                form[name] = value;

            Uri sent = HttpModule.WebAddress(tokenUrl);
            using HttpRequestMessage request = new(HttpMethod.Post, sent);
            ScriptHttp http = HttpModule.CheckAllowed(script, request.Method, sent, tokenUrl);
            if (basic)
            {
                string pair =
                    $"{Uri.EscapeDataString(clientId)}:{Uri.EscapeDataString(secret ?? "")}";
                request.Headers.Authorization = new AuthenticationHeaderValue(
                    "Basic",
                    Convert.ToBase64String(Encoding.UTF8.GetBytes(pair))
                );
            }
            else
            {
                form["client_id"] = clientId;
                if (secret != null)
                    form["client_secret"] = secret;
            }

            request.Content = new FormUrlEncodedContent(form);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            string text;
            HttpStatusCode status;
            try
            {
                using HttpResponseMessage response = HttpModule
                    .ClientFor(http)
                    .Send(request, HttpCompletionOption.ResponseHeadersRead, script.Cancellation);
                HttpModule.CheckRedirect(http, response, sent, tokenUrl);
                status = response.StatusCode;
                text = HttpResponse.Decode(
                    HttpModule.ReadBody(
                        response,
                        http.MaxResponseBytes,
                        tokenUrl,
                        script.Cancellation
                    ),
                    response.Content.Headers.ContentType?.CharSet
                );
            }
            catch (HttpRequestException e)
            {
                throw new ScriptError($"Can't reach {tokenUrl}: {e.Message}", e);
            }

            JsonElement reply;
            try
            {
                reply = JsonDocument.Parse(text).RootElement.Clone();
            }
            catch (JsonException)
            {
                throw new ScriptError(
                    $"The token endpoint replied with {(int)status} and not JSON: {Shorten(text)}"
                );
            }

            if ((int)status is < 200 or > 299 || !reply.TryGetProperty("access_token", out _))
            {
                string error = reply.TryGetProperty("error", out JsonElement code)
                    ? code.ToString()
                    : "no access token";
                string description = reply.TryGetProperty("error_description", out JsonElement why)
                    ? $" ({why})"
                    : "";
                throw new ScriptError(
                    $"The token request failed with {(int)status}: {error}{description}."
                );
            }

            return reply;
        }

        private static string Shorten(string text) => text.Length > 200 ? text[..200] + "…" : text;
    }

    /// <summary>
    /// The page the browser comes back to after sign-in: a listener on the loopback address that
    /// takes the first request for the redirect path and answers it with a page saying so.
    /// </summary>
    private sealed class Callback : IDisposable
    {
        private readonly List<TcpListener> listeners;
        private readonly string path;

        private Callback(List<TcpListener> listeners, string redirectUri, string path)
        {
            this.listeners = listeners;
            RedirectUri = redirectUri;
            this.path = path;
        }

        public string RedirectUri { get; }

        public static Callback Listen(string? redirectUri)
        {
            if (redirectUri == null)
            {
                TcpListener listener = new(IPAddress.Loopback, 0);
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                return new Callback([listener], $"http://127.0.0.1:{port}/callback", "/callback");
            }

            if (
                !Uri.TryCreate(redirectUri, UriKind.Absolute, out Uri? uri)
                || uri.Scheme != "http"
                || !uri.IsLoopback
            )
                throw new ScriptError(
                    $"The redirectUri must be an http address on this computer, such as http://localhost:8400/callback, not {redirectUri}."
                );

            // "localhost" can reach either loopback address, so listen on both.
            List<TcpListener> listeners = [];
            IPAddress[] addresses =
                uri.HostNameType == UriHostNameType.Dns
                    ? [IPAddress.Loopback, IPAddress.IPv6Loopback]
                    : [IPAddress.Parse(uri.Host)];
            foreach (IPAddress address in addresses)
            {
                try
                {
                    TcpListener listener = new(address, uri.Port);
                    listener.Start();
                    listeners.Add(listener);
                }
                catch (SocketException) when (address.AddressFamily == AddressFamily.InterNetworkV6)
                {
                    // No IPv6 here.
                }
                catch (SocketException e)
                {
                    throw new ScriptError(
                        $"Can't listen for the sign-in reply on {redirectUri}: {e.Message}",
                        e
                    );
                }
            }

            return new Callback(listeners, redirectUri, uri.AbsolutePath);
        }

        /// <summary>The query of the request to the redirect path, once the browser makes it.</summary>
        public Dictionary<string, string> Wait(TimeSpan timeout, CancellationToken cancellation)
        {
            using CancellationTokenSource timer = CancellationTokenSource.CreateLinkedTokenSource(
                cancellation
            );
            timer.CancelAfter(timeout);
            TaskCompletionSource<Dictionary<string, string>> reply = new(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            foreach (TcpListener listener in listeners)
                _ = Serve(listener, reply, timer.Token);

            try
            {
                return reply.Task.WaitAsync(timer.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                throw new ScriptError($"Nobody signed in within {timeout.TotalSeconds} seconds.");
            }
            finally
            {
                timer.Cancel();
            }
        }

        /// <summary>
        /// Answers each connection on its own, since a browser may open one it never sends a
        /// request on, until one brings the reply.
        /// </summary>
        private async Task Serve(
            TcpListener listener,
            TaskCompletionSource<Dictionary<string, string>> reply,
            CancellationToken cancellation
        )
        {
            try
            {
                while (!reply.Task.IsCompleted)
                {
                    TcpClient client = await listener.AcceptTcpClientAsync(cancellation);
                    _ = Task.Run(
                        async () =>
                        {
                            using (client)
                            {
                                try
                                {
                                    if (await Answer(client, cancellation) is { } query)
                                        reply.TrySetResult(query);
                                }
                                catch (Exception e)
                                    when (e
                                            is IOException
                                                or OperationCanceledException
                                                or SocketException
                                    )
                                {
                                    // A connection that closed or never asked for anything.
                                }
                            }
                        },
                        CancellationToken.None
                    );
                }
            }
            catch (Exception e)
                when (e is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                // Stopped listening.
            }
        }

        /// <summary>Reads one request and answers it; the query if it was for the redirect path.</summary>
        private async Task<Dictionary<string, string>?> Answer(
            TcpClient client,
            CancellationToken cancellation
        )
        {
            NetworkStream stream = client.GetStream();
            using StreamReader reader = new(stream, Encoding.ASCII, leaveOpen: true);
            string? requestLine = await reader.ReadLineAsync(cancellation);
            while (await reader.ReadLineAsync(cancellation) is { Length: > 0 })
            {
                // Skip the headers.
            }

            string target = requestLine?.Split(' ') is [_, var t, ..] ? t : "";
            int question = target.IndexOf('?');
            bool ours = (question < 0 ? target : target[..question]) == path;

            string page = ours
                ? "<!DOCTYPE html><title>Signed in</title><p style=\"font-family:sans-serif\">Signed in. You can close this tab and go back to your script.</p>"
                : "Not found";
            byte[] body = Encoding.UTF8.GetBytes(page);
            string head =
                $"HTTP/1.1 {(ours ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), cancellation);
            await stream.WriteAsync(body, cancellation);
            await stream.FlushAsync(cancellation);

            if (!ours)
                return null;

            var parsed = HttpUtility.ParseQueryString(question < 0 ? "" : target[(question + 1)..]);
            return parsed.AllKeys.OfType<string>().ToDictionary(k => k, k => parsed[k] ?? "");
        }

        public void Dispose()
        {
            foreach (TcpListener listener in listeners)
                listener.Stop();
        }
    }
}

/// <summary>
/// An OAuth token. Reading accessToken gives one that hasn't expired: a new one is fetched with
/// the refresh token, or by asking again for a client credentials or password token.
/// </summary>
public sealed class OAuthToken : IBearerToken
{
    /// <summary>How long before it expires a token is treated as expired, so it doesn't run out mid-request.</summary>
    private static readonly TimeSpan Margin = TimeSpan.FromSeconds(30);

    private readonly OAuthModule.TokenRequest request;
    private readonly Dictionary<string, string>? grant;
    private readonly object gate = new();
    private string accessToken = "";
    private string? refreshToken;
    private DateTimeOffset? expires;

    internal OAuthToken(OAuthModule.TokenRequest request, Dictionary<string, string>? grant)
    {
        this.request = request;
        this.grant = grant;
    }

    /// <summary>Replaced by tests to move time on.</summary>
    internal static Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    [Doc("The access token, fetching a new one first if it has expired.")]
    public string AccessToken => Current();

    [Doc(
        "When the access token expires, in seconds since 1 January 1970 (UTC) as clock() gives; nil if the server didn't say."
    )]
    public double? ExpiresAt => expires?.ToUnixTimeMilliseconds() / 1000.0;

    [Doc("Fetches a new access token now, whether or not the old one has expired.")]
    public void Refresh()
    {
        lock (gate)
            RefreshLocked();
    }

    string IBearerToken.Current(CancellationToken cancellation) => Current();

    private string Current()
    {
        lock (gate)
        {
            if (expires is { } when && Now() >= when - Margin)
                RefreshLocked();

            return accessToken;
        }
    }

    internal void Update(JsonElement reply)
    {
        accessToken = reply.GetProperty("access_token").GetString() ?? "";
        if (
            reply.TryGetProperty("refresh_token", out JsonElement refresh)
            && refresh.GetString() is { } newRefresh
        )
            refreshToken = newRefresh;
        expires =
            reply.TryGetProperty("expires_in", out JsonElement seconds)
            && ReadSeconds(seconds) is { } lifetime
                ? Now() + TimeSpan.FromSeconds(lifetime)
                : null;
    }

    private static double? ReadSeconds(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.String when double.TryParse(value.GetString(), out double parsed) =>
                parsed,
            _ => null,
        };

    private void RefreshLocked()
    {
        if (refreshToken != null)
            Update(
                request.Send(
                    new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken },
                    includeScopes: false
                )
            );
        else if (grant != null)
            Update(request.Send(grant, includeScopes: true));
        else
            throw new ScriptError(
                "The token has expired, and the server gave no refresh token to get another. Sign in again."
            );
    }

    public override string ToString() => "<OAuthToken>";
}
