using System.Net.Http.Headers;
using System.Runtime.ExceptionServices;
using System.Text;
using Smolt.Modules;
using Smolt.Runtime;

namespace Smolt.StandardLibrary;

[SmoltModule("Http")]
[Doc(
    """
    HTTP requests. Each function takes the URL and, optionally, a map of options: "headers" (a map),
    "query" (a map added to the URL), a body as "json" (any value), "form" (a map) or "body" (a string),
    "timeout" in seconds (100 if not given), "token" (a string or an OAuth token, sent as a bearer token)
    and "auth" (a list of a user name and password, sent as basic authentication).
    A response that isn't a success is returned like any other: check response.ok or response.status.
    Http.all sends several requests at once.
    """
)]
public static class HttpModule
{
    private const double DefaultTimeout = 100;

    private const int DefaultLimit = 8;

    private static readonly string[] OptionNames =
    [
        "headers",
        "query",
        "json",
        "form",
        "body",
        "timeout",
        "token",
        "auth",
    ];

    internal static readonly HttpClient Client = new(
        // No cookies are kept: one script's would otherwise go out with another's requests.
        new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            UseCookies = false,
        }
    )
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    // For a host that limits the URLs scripts reach and gives no client of its own: redirects
    // come back to the script, whose request to the new place is checked in turn.
    private static readonly HttpClient Unredirected = new(
        new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AllowAutoRedirect = false,
            UseCookies = false,
        }
    )
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    /// <summary>What a script is told when its host set no <see cref="ScriptHttp"/>.</summary>
    internal const string NotSetUp =
        "Http isn't set up for this script: the host must set SmoltLang.Http to allow requests.";

    /// <summary>The client a script's requests go through: the host's, or one of Smolt's own.</summary>
    internal static HttpClient ClientFor(ScriptHttp http) =>
        http.Client ?? (http.LimitsUrls ? Unredirected : Client);

    /// <summary>
    /// The host's policy for the script's requests, having checked it allows this one's URL and
    /// method; refuses the request when it doesn't, or when there is no policy.
    /// </summary>
    internal static ScriptHttp CheckAllowed(
        IScriptContext script,
        HttpMethod method,
        Uri address,
        string written
    )
    {
        if (script is not Interpreter { Http: { } http })
            throw Refused(NotSetUp);
        if (!http.AllowsUrl(address))
            throw Refused($"This script may not send requests to '{written}'.");
        if (!http.AllowsMethod(method.Method))
            throw Refused($"This script may not send {method.Method} requests.");
        if (http.Allow is { } allow && !allow(address))
            throw Refused($"This script may not send requests to '{written}'.");
        return http;
    }

    /// <summary>An error for a request the host doesn't allow.</summary>
    internal static RuntimeError Refused(string message) =>
        new(message) { Kind = ErrorKinds.Refused };

    /// <summary>Refuses a response that a client of the host's followed a redirect to a URL that isn't allowed.</summary>
    internal static void CheckRedirect(
        ScriptHttp http,
        HttpResponseMessage response,
        Uri? sent,
        string url
    )
    {
        if (
            response.RequestMessage?.RequestUri is { } final
            && final != sent
            && !http.Permits(final)
        )
            throw Refused(
                $"The request to {url} was redirected to '{final}', where this script may not send requests."
            );
    }

    /// <summary>
    /// A response's body, refused as soon as it comes to more than the most the script may
    /// receive, without reading the rest.
    /// </summary>
    internal static byte[] ReadBody(
        HttpResponseMessage response,
        long? most,
        string url,
        CancellationToken cancellation
    )
    {
        if (most is not { } limit)
            return response.Content.ReadAsByteArrayAsync(cancellation).GetAwaiter().GetResult();

        RuntimeError tooLarge = Refused(
            $"The response from {url} is more than the {limit} bytes this script may receive."
        );
        if (response.Content.Headers.ContentLength > limit)
            throw tooLarge;

        using Stream stream = response
            .Content.ReadAsStreamAsync(cancellation)
            .GetAwaiter()
            .GetResult();
        using MemoryStream body = new();
        byte[] buffer = new byte[16 * 1024];
        int read;
        while (
            (read = stream.ReadAsync(buffer, cancellation).AsTask().GetAwaiter().GetResult()) > 0
        )
        {
            if (body.Length + read > limit)
                throw tooLarge;
            body.Write(buffer, 0, read);
        }

        return body.ToArray();
    }

    [Doc("Sends a GET request and returns the response.")]
    public static HttpResponse Get(
        IScriptContext script,
        string url,
        IDictionary<string, object?>? options = null
    ) => Send(script, HttpMethod.Get, url, options);

    [Doc("Sends a POST request and returns the response.")]
    public static HttpResponse Post(
        IScriptContext script,
        string url,
        IDictionary<string, object?>? options = null
    ) => Send(script, HttpMethod.Post, url, options);

    [Doc("Sends a PUT request and returns the response.")]
    public static HttpResponse Put(
        IScriptContext script,
        string url,
        IDictionary<string, object?>? options = null
    ) => Send(script, HttpMethod.Put, url, options);

    [Doc("Sends a PATCH request and returns the response.")]
    public static HttpResponse Patch(
        IScriptContext script,
        string url,
        IDictionary<string, object?>? options = null
    ) => Send(script, HttpMethod.Patch, url, options);

    [Doc("Sends a DELETE request and returns the response.")]
    public static HttpResponse Delete(
        IScriptContext script,
        string url,
        IDictionary<string, object?>? options = null
    ) => Send(script, HttpMethod.Delete, url, options);

    [Doc(
        "Sends a request with any method, such as \"HEAD\" or \"OPTIONS\", and returns the response."
    )]
    public static HttpResponse Request(
        IScriptContext script,
        string method,
        string url,
        IDictionary<string, object?>? options = null
    ) => Send(script, new HttpMethod(method.ToUpperInvariant()), url, options);

    [Doc(
        """
        Sends several requests at once and returns their responses in the same order. Each request is a URL,
        sent as a GET, or a map with "url" and, optionally, "method" and the options the other functions take.
        The options may give "limit", the most requests to have in flight at once (8 if not given).
        When requests fail, the error of the first of them is raised once they have all finished.
        """
    )]
    public static List<HttpResponse> All(
        IScriptContext script,
        IList<object?> requests,
        IDictionary<string, object?>? options = null
    )
    {
        int limit = Limit(options);

        // Requests are built here, on the script's own thread, and only sent in parallel.
        List<Prepared> prepared = [];
        try
        {
            foreach (object? item in requests)
                prepared.Add(PrepareItem(script, item));
        }
        catch
        {
            prepared.ForEach(p => p.Request.Dispose());
            throw;
        }

        HttpResponse?[] responses = new HttpResponse?[prepared.Count];
        Exception?[] failures = new Exception?[prepared.Count];
        Parallel.For(0, prepared.Count, new ParallelOptions { MaxDegreeOfParallelism = limit }, i =>
        {
            try
            {
                responses[i] = Execute(script, prepared[i]);
            }
            catch (Exception e)
            {
                failures[i] = e;
            }
        });

        if (failures.FirstOrDefault(f => f != null) is { } failure)
            ExceptionDispatchInfo.Throw(failure);

        return responses.Select(r => r!).ToList();
    }

    private static int Limit(IDictionary<string, object?>? options)
    {
        if (options == null)
            return DefaultLimit;

        if (options.Keys.FirstOrDefault(k => k != "limit") is { } unknown)
            throw new ScriptError(
                $"Http.all has no option \"{unknown}\". The only option is limit."
            );

        return Option(options, "limit") switch
        {
            null => DefaultLimit,
            decimal count when count >= 1 && count == decimal.Truncate(count) => (int)
                Math.Min(count, int.MaxValue),
            double count when count >= 1 && count == Math.Floor(count) => (int)
                Math.Min(count, int.MaxValue),
            var other => throw new ScriptError(
                $"The limit must be a whole number from 1 up, not {FileModule.Printed(other)}."
            ),
        };
    }

    /// <summary>One of Http.all's requests: a URL, or a map of the url, the method and the options.</summary>
    private static Prepared PrepareItem(IScriptContext script, object? item)
    {
        if (item is string url)
            return Prepare(script, HttpMethod.Get, url, null);

        if (
            item is not IDictionary<string, object?> map
            || Option(map, "url") is not string address
        )
            throw new ScriptError(
                $"Each request must be a URL or a map with a \"url\", not {FileModule.Printed(item)}."
            );

        string method = Option(map, "method") switch
        {
            null => "GET",
            string text => text.ToUpperInvariant(),
            var other => throw new ScriptError(
                $"The method must be a string, not {FileModule.Printed(other)}."
            ),
        };

        Dictionary<string, object?> options = map.Where(e => e.Key is not ("url" or "method"))
            .ToDictionary();
        return Prepare(script, new HttpMethod(method), address, options);
    }

    private static HttpResponse Send(
        IScriptContext script,
        HttpMethod method,
        string url,
        IDictionary<string, object?>? options
    ) => Execute(script, Prepare(script, method, url, options));

    /// <summary>A request ready to send, with what is needed to report it and the policy it was checked against.</summary>
    private sealed record Prepared(
        HttpRequestMessage Request,
        string Url,
        double Timeout,
        ScriptHttp Policy
    );

    private static Prepared Prepare(
        IScriptContext script,
        HttpMethod method,
        string url,
        IDictionary<string, object?>? options
    )
    {
        options ??= new Dictionary<string, object?>();
        if (options.Keys.FirstOrDefault(k => !OptionNames.Contains(k)) is { } unknown)
            throw new ScriptError(
                $"Http has no option \"{unknown}\". The options are {string.Join(", ", OptionNames)}."
            );

        double timeout = Option(options, "timeout") switch
        {
            null => DefaultTimeout,
            decimal seconds when seconds > 0 => (double)seconds,
            double seconds when seconds > 0 => seconds,
            var other => throw new ScriptError(
                $"The timeout must be a number of seconds above 0, not {FileModule.Printed(other)}."
            ),
        };

        Uri address = Address(url, Option(options, "query"));
        ScriptHttp http = CheckAllowed(script, method, address, url);
        HttpRequestMessage request = new(method, address);
        try
        {
            request.Content = Body(options);
            AddHeaders(request, Option(options, "headers"), http);
            if (Option(options, "token") is { } token)
            {
                if (Option(options, "auth") != null)
                    throw new ScriptError(
                        "Give only one of the options token and auth: they each sign the request in."
                    );
                CheckAuthorization(http, "token");
                string bearer = Bearer(token, script.Cancellation);
                CheckHeaderText("Authorization", bearer);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            }
            else if (Option(options, "auth") is { } auth)
            {
                CheckAuthorization(http, "auth");
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Basic(auth));
            }

            if (http.MaxRequestBytes is { } most && SizeOf(request) is var size && size > most)
                throw Refused(
                    $"The request to {url} comes to {size} bytes, more than the {most} this script may send."
                );
        }
        catch
        {
            request.Dispose();
            throw;
        }

        return new Prepared(request, url, timeout, http);
    }

    /// <summary>
    /// Refuses a header name or value with a line break or other control character, whatever the
    /// policy: written as it is, it would add headers of its own, or a request, to what is sent.
    /// </summary>
    private static void CheckHeaderText(string name, string text)
    {
        if (text.Any(c => char.IsControl(c) && c != '\t'))
            throw Refused(
                $"The header {Printable(name)} has a line break or other control character, which can't be sent."
            );
    }

    private static string Printable(string text) =>
        new(text.Select(c => char.IsControl(c) ? '?' : c).ToArray());

    private static void CheckAuthorization(ScriptHttp http, string option)
    {
        if (!http.AllowsHeader("Authorization"))
            throw Refused(
                $"This script may not send the header Authorization, which the {option} option sets."
            );
    }

    /// <summary>What a request comes to: its method and URL, its headers and its body, in bytes.</summary>
    private static long SizeOf(HttpRequestMessage request)
    {
        long size =
            request.Method.Method.Length
            + Encoding.UTF8.GetByteCount(request.RequestUri?.AbsoluteUri ?? "");
        long body = request.Content?.Headers.ContentLength ?? 0;
        IEnumerable<KeyValuePair<string, HeaderStringValues>> headers = request
            .Headers
            .NonValidated;
        if (request.Content != null)
            headers = headers.Concat(request.Content.Headers.NonValidated);
        foreach ((string name, HeaderStringValues values) in headers)
        {
            foreach (string value in values)
                size += name.Length + 2 + Encoding.UTF8.GetByteCount(value);
        }

        return size + body;
    }

    private static HttpResponse Execute(IScriptContext script, Prepared prepared)
    {
        (HttpRequestMessage request, string url, double timeout, ScriptHttp http) = prepared;
        using HttpRequestMessage _ = request;
        using CancellationTokenSource timer = CancellationTokenSource.CreateLinkedTokenSource(
            script.Cancellation
        );
        timer.CancelAfter(TimeSpan.FromSeconds(timeout));
        try
        {
            Uri? sent = request.RequestUri; // a redirect the client follows changes the request's
            using HttpResponseMessage response = ClientFor(http)
                .Send(request, HttpCompletionOption.ResponseHeadersRead, timer.Token);
            CheckRedirect(http, response, sent, url);
            byte[] body = ReadBody(response, http.MaxResponseBytes, url, timer.Token);
            return new HttpResponse(
                (int)response.StatusCode,
                Headers(response),
                body,
                response.Content.Headers.ContentType?.CharSet,
                Cookies(response)
            );
        }
        catch (OperationCanceledException) when (!script.Cancellation.IsCancellationRequested)
        {
            throw new ScriptError($"The request to {url} took longer than {timeout} seconds.");
        }
        catch (HttpRequestException e)
        {
            throw new ScriptError($"Can't reach {url}: {e.Message}", e);
        }
    }

    private static object? Option(IDictionary<string, object?> options, string name) =>
        options.TryGetValue(name, out object? value) ? value : null;

    /// <summary>A URL a script gave, which must be a full http or https one.</summary>
    internal static Uri WebAddress(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? address)
        && address.Scheme is "http" or "https"
            ? address
            : throw new ScriptError($"'{url}' isn't a full http or https URL.");

    private static Uri Address(string url, object? query)
    {
        Uri address = WebAddress(url);
        if (query == null)
            return address;

        string added = string.Join(
            "&",
            Pairs(query, "query")
                .Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}")
        );
        UriBuilder builder = new(address);
        builder.Query = builder.Query.Length > 1 ? builder.Query[1..] + "&" + added : added;
        return builder.Uri;
    }

    private static HttpContent? Body(IDictionary<string, object?> options)
    {
        string[] given = new[] { "json", "form", "body" }.Where(options.ContainsKey).ToArray();
        if (given.Length > 1)
            throw new ScriptError(
                $"Give only one of the options {string.Join(", ", given)}: they are each a body."
            );

        if (options.TryGetValue("json", out object? json))
            return new StringContent(JsonModule.Stringify(json), Encoding.UTF8, "application/json");

        if (options.TryGetValue("form", out object? form))
            return new FormUrlEncodedContent(Pairs(form, "form"));

        if (options.TryGetValue("body", out object? body))
            return new StringContent(
                body as string
                    ?? throw new ScriptError(
                        "The body must be a string; use json for other values."
                    )
            );

        return null;
    }

    private static void AddHeaders(HttpRequestMessage request, object? headers, ScriptHttp http)
    {
        if (headers == null)
            return;

        foreach ((string name, string value) in Pairs(headers, "headers"))
        {
            CheckHeaderText(name, name);
            CheckHeaderText(name, value);
            if (!http.AllowsHeader(name))
                throw Refused($"This script may not send the header {name}.");

            if (request.Headers.TryAddWithoutValidation(name, value))
                continue;

            // Content headers such as Content-Type belong to the body.
            if (
                request.Content == null
                || !ReplaceContentHeader(request.Content.Headers, name, value)
            )
                throw new ScriptError(
                    $"The header {name} can't be sent{(request.Content == null ? " without a body" : "")}."
                );
        }
    }

    private static bool ReplaceContentHeader(HttpContentHeaders headers, string name, string value)
    {
        headers.Remove(name);
        return headers.TryAddWithoutValidation(name, value);
    }

    /// <summary>A map's entries, with the values in their printed form.</summary>
    private static IEnumerable<KeyValuePair<string, string>> Pairs(object? map, string option) =>
        map is IDictionary<string, object?> entries
            ? entries.Select(e => KeyValuePair.Create(e.Key, FileModule.Printed(e.Value))).ToList()
            : throw new ScriptError($"The {option} option must be a map.");

    private static string Bearer(object token, CancellationToken cancellation) =>
        token switch
        {
            string text => text,
            IBearerToken bearer => bearer.Current(cancellation),
            _ => throw new ScriptError("The token option must be a string or an OAuth token."),
        };

    /// <summary>"auth": [user, password], as the Basic scheme's base64 of "user:password".</summary>
    private static string Basic(object auth) =>
        auth is IList<object?> { Count: 2 } pair
        && pair[0] is string user
        && pair[1] is string password
            ? Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}"))
            : throw new ScriptError(
                "The auth option must be a list of a user name and a password, such as [\"ada\", \"secret\"]."
            );

    /// <summary>The cookies the response sets, by name: the value before any attributes.</summary>
    private static Dictionary<string, string> Cookies(HttpResponseMessage response)
    {
        Dictionary<string, string> cookies = [];
        if (!response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? values))
            return cookies;

        foreach (string cookie in values)
        {
            string pair = cookie.Split(';', 2)[0];
            int equals = pair.IndexOf('=');
            if (equals > 0)
                cookies[pair[..equals].Trim()] = pair[(equals + 1)..].Trim();
        }

        return cookies;
    }

    private static Dictionary<string, string> Headers(HttpResponseMessage response) =>
        response
            .Headers.Concat(response.Content.Headers)
            .GroupBy(h => h.Key.ToLowerInvariant())
            .ToDictionary(g => g.Key, g => string.Join(", ", g.SelectMany(h => h.Value)));
}

/// <summary>A token Http can send as "Authorization: Bearer ...", fetching a fresh one when it has expired.</summary>
internal interface IBearerToken
{
    string Current(CancellationToken cancellation);
}

/// <summary>What an Http request gives back.</summary>
public sealed class HttpResponse
{
    private readonly byte[] body;
    private readonly string? charset;
    private string? text;

    public HttpResponse(int status, Dictionary<string, string> headers, string text)
        : this(status, headers, Encoding.UTF8.GetBytes(text), "utf-8", [])
    {
        this.text = text;
    }

    internal HttpResponse(
        int status,
        Dictionary<string, string> headers,
        byte[] body,
        string? charset,
        Dictionary<string, string> cookies
    )
    {
        Status = status;
        Headers = headers;
        Cookies = cookies;
        this.body = body;
        this.charset = charset;
    }

    [Doc("The status code, such as 200 or 404.")]
    public int Status { get; }

    [Doc("True for a success, a status from 200 to 299.")]
    public bool Ok => Status is >= 200 and <= 299;

    [Doc("The response headers, by name in lower case.")]
    public Dictionary<string, string> Headers { get; }

    [Doc("The cookies the response sets, by name: each one's value, without its attributes.")]
    public Dictionary<string, string> Cookies { get; }

    [Doc("The body as text, decoded with the character set the response names, or as UTF-8.")]
    public string Text => text ??= Decode(body, charset);

    [Doc(
        "The body as a list of bytes (numbers from 0 to 255), for pictures, archives and other files that aren't text."
    )]
    public byte[] Bytes => body;

    [Doc("Reads the body as JSON: objects become maps, arrays lists.")]
    public object? Json() => JsonModule.Parse(Text);

    public override string ToString() => $"<Response {Status}>";

    /// <summary>As HttpContent.ReadAsStringAsync does: the charset, else a byte order mark, else UTF-8.</summary>
    internal static string Decode(byte[] body, string? charset)
    {
        Encoding? encoding = null;
        if (charset != null)
        {
            try
            {
                encoding = Encoding.GetEncoding(charset.Trim('"'));
            }
            catch (ArgumentException) { }
        }

        using MemoryStream stream = new(body);
        using StreamReader reader = new(
            stream,
            encoding ?? Encoding.UTF8,
            detectEncodingFromByteOrderMarks: encoding == null
        );
        return reader.ReadToEnd();
    }
}
