using System.Net.Http.Headers;
using System.Runtime.ExceptionServices;
using System.Text;
using Smolt.Modules;

namespace Smolt.StandardLibrary;

[SmoltModule("Http")]
[Doc(
    """
    HTTP requests. Each function takes the URL and, optionally, a map of options: "headers" (a map),
    "query" (a map added to the URL), a body as "json" (any value), "form" (a map) or "body" (a string),
    "timeout" in seconds (100 if not given) and "token" (a string or an OAuth token, sent as a bearer token).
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
    ];

    internal static readonly HttpClient Client = new(
        new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }
    )
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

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

    /// <summary>A request ready to send, with what is needed to report it.</summary>
    private sealed record Prepared(HttpRequestMessage Request, string Url, double Timeout);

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

        HttpRequestMessage request = new(method, Address(url, Option(options, "query")));
        try
        {
            request.Content = Body(options);
            AddHeaders(request, Option(options, "headers"));
            if (Option(options, "token") is { } token)
                request.Headers.Authorization = new AuthenticationHeaderValue(
                    "Bearer",
                    Bearer(token, script.Cancellation)
                );
        }
        catch
        {
            request.Dispose();
            throw;
        }

        return new Prepared(request, url, timeout);
    }

    private static HttpResponse Execute(IScriptContext script, Prepared prepared)
    {
        (HttpRequestMessage request, string url, double timeout) = prepared;
        using HttpRequestMessage _ = request;
        using CancellationTokenSource timer = CancellationTokenSource.CreateLinkedTokenSource(
            script.Cancellation
        );
        timer.CancelAfter(TimeSpan.FromSeconds(timeout));
        try
        {
            using HttpResponseMessage response = Client.Send(request, timer.Token);
            string text = response.Content.ReadAsStringAsync(timer.Token).GetAwaiter().GetResult();
            return new HttpResponse((int)response.StatusCode, Headers(response), text);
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

    private static Uri Address(string url, object? query)
    {
        if (
            !Uri.TryCreate(url, UriKind.Absolute, out Uri? address)
            || address.Scheme is not ("http" or "https")
        )
            throw new ScriptError($"'{url}' isn't a full http or https URL.");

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

    private static void AddHeaders(HttpRequestMessage request, object? headers)
    {
        if (headers == null)
            return;

        foreach ((string name, string value) in Pairs(headers, "headers"))
        {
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
public sealed class HttpResponse(int status, Dictionary<string, string> headers, string text)
{
    [Doc("The status code, such as 200 or 404.")]
    public int Status { get; } = status;

    [Doc("True for a success, a status from 200 to 299.")]
    public bool Ok => Status is >= 200 and <= 299;

    [Doc("The response headers, by name in lower case.")]
    public Dictionary<string, string> Headers { get; } = headers;

    [Doc("The body as text.")]
    public string Text { get; } = text;

    [Doc("Reads the body as JSON: objects become maps, arrays lists.")]
    public object? Json() => JsonModule.Parse(Text);

    public override string ToString() => $"<Response {Status}>";
}
