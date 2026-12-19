namespace Smolt;

/// <summary>
/// What a script's <c>Http</c> (and <c>OAuth</c>) may send, set as <see cref="SmoltLang.Http"/>:
/// the URLs it may reach (<see cref="Urls"/>), the methods (<see cref="Methods"/>, GET unless
/// others are named) and headers (<see cref="Headers"/>) it may use, how large a request and a
/// response may be, and the <see cref="HttpClient"/> it sends through. With no
/// <see cref="ScriptHttp"/> at all, a script may send nothing.
/// </summary>
/// <remarks>
/// When the URLs are limited (anything but <see cref="Any"/>, or an <paramref name="allow"/>) and
/// there is no client, redirects aren't followed: a script gets the 3xx response and its
/// <c>location</c>, and a request there is checked like any other. A client of the host's
/// follows redirects as it is set to, so the URL a response finally came from is checked too,
/// and the response refused when it isn't allowed; turn redirects off in its handler
/// (<c>AllowAutoRedirect = false</c>) so a request is never sent where it may not go.
/// </remarks>
/// <param name="client">The client to send through; null for Smolt's own.</param>
/// <param name="allow">
/// A last check of each URL the lists allow, for rules a prefix can't say; null for none.
/// </param>
public sealed class ScriptHttp(HttpClient? client = null, Func<Uri, bool>? allow = null)
{
    /// <summary>In <see cref="Urls"/>, <see cref="Methods"/> or <see cref="Headers"/>: any at all.</summary>
    public const string Any = "*";

    /// <summary>
    /// The request headers a script may set when <see cref="Headers"/> isn't given: Accept,
    /// Accept-Language, Content-Type, If-None-Match, If-Modified-Since and User-Agent.
    /// </summary>
    public static IReadOnlyList<string> DefaultHeaders { get; } =
    [
        "Accept",
        "Accept-Language",
        "Content-Type",
        "If-None-Match",
        "If-Modified-Since",
        "User-Agent",
    ];

    /// <summary>
    /// Any URL, method and header, through Smolt's own client: for scripts that are the user's
    /// own, as the command line and the editor run them.
    /// </summary>
    public static ScriptHttp Unrestricted { get; } =
        new()
        {
            Urls = [Any],
            Methods = [Any],
            Headers = [Any],
        };

    private readonly IReadOnlyList<string> urls = [];
    private readonly UrlPrefix[] prefixes = [];
    private readonly bool anyUrl;

    public HttpClient? Client { get; } = client;

    /// <summary>A last check of each URL the lists allow; null for none.</summary>
    public Func<Uri, bool>? Allow { get; } = allow;

    /// <summary>
    /// The URLs a script may send to, as prefixes: <c>https://api.example.com/orders</c> allows
    /// that URL and those under it (<c>/orders/1</c>, <c>/orders?page=2</c>), not
    /// <c>/orders-admin</c>, and only with that scheme, host (exactly, ignoring case) and port.
    /// A prefix ending in <c>/</c> allows only what is under it. A query or fragment in a prefix
    /// is ignored. Empty (the default) allows none; <see cref="Any"/> allows every URL.
    /// </summary>
    /// <exception cref="ArgumentException">A prefix isn't a full http or https URL.</exception>
    public IReadOnlyList<string> Urls
    {
        get => urls;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            urls = value;
            anyUrl = value.Contains(Any);
            prefixes = value.Where(u => u != Any).Select(UrlPrefix.Parse).ToArray();
        }
    }

    private readonly IReadOnlyList<string> methods = ["GET"];
    private readonly IReadOnlyList<string> headers = DefaultHeaders;

    /// <summary>The methods a script may send, ignoring case; GET alone by default.</summary>
    /// <exception cref="ArgumentNullException">Given null; give an empty list to allow none.</exception>
    public IReadOnlyList<string> Methods
    {
        get => methods;
        init => methods = value ?? throw new ArgumentNullException(nameof(Methods));
    }

    /// <summary>
    /// The request headers a script may set, ignoring case; <see cref="DefaultHeaders"/> by
    /// default. The <c>token</c> and <c>auth</c> options set Authorization, so they need it named.
    /// </summary>
    /// <exception cref="ArgumentNullException">Given null; give an empty list to allow none.</exception>
    public IReadOnlyList<string> Headers
    {
        get => headers;
        init => headers = value ?? throw new ArgumentNullException(nameof(Headers));
    }

    /// <summary>
    /// The most a request may come to, its URL, headers and body together, in bytes; null for
    /// no limit.
    /// </summary>
    public long? MaxRequestBytes { get; init; }

    /// <summary>
    /// The most a response's body may come to, in bytes; null for no limit. A larger response is
    /// refused as it arrives, without reading the rest.
    /// </summary>
    public long? MaxResponseBytes { get; init; }

    /// <summary>Whether <see cref="Urls"/> allows a URL. <see cref="Allow"/> isn't asked.</summary>
    public bool AllowsUrl(Uri url) => anyUrl || prefixes.Any(p => p.Matches(url));

    internal bool AllowsMethod(string method) =>
        Methods.Any(m => m == Any || string.Equals(m, method, StringComparison.OrdinalIgnoreCase));

    internal bool AllowsHeader(string name) =>
        Headers.Any(h => h == Any || string.Equals(h, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether the URL passes both the list and the host's own check.</summary>
    internal bool Permits(Uri url) => AllowsUrl(url) && Allow?.Invoke(url) != false;

    /// <summary>Whether Smolt's own client should leave redirects to the script.</summary>
    internal bool LimitsUrls => !anyUrl || Allow != null;

    /// <summary>One of <see cref="Urls"/>: a scheme, host and port, and a path it allows under.</summary>
    private sealed record UrlPrefix(string Scheme, string Host, int Port, string Path)
    {
        public static UrlPrefix Parse(string written)
        {
            if (
                written == null
                || written.Contains('*')
                || !Uri.TryCreate(written, UriKind.Absolute, out Uri? url)
                || url.Scheme is not ("http" or "https")
                || url.UserInfo.Length > 0
            )
                throw new ArgumentException(
                    $"'{written}' isn't a full http or https URL to allow, such as https://api.example.com/orders.",
                    nameof(Urls)
                );

            return new UrlPrefix(url.Scheme, url.IdnHost, url.Port, url.AbsolutePath);
        }

        public bool Matches(Uri url) =>
            url.IsAbsoluteUri
            && url.Scheme == Scheme
            && string.Equals(url.IdnHost, Host, StringComparison.OrdinalIgnoreCase)
            && url.Port == Port
            && UnderPath(url.AbsolutePath);

        // On a segment boundary: /orders allows /orders and /orders/1, not /orders-admin. Under
        // a path, an encoded separator or escape, or a ';' (a parameter some servers drop before
        // resolving '..'), is refused, as the server may read it as a path outside the prefix.
        private bool UnderPath(string path) =>
            (Path == "/" || !MayLeaveThePath(path))
            && (
                Path.EndsWith('/')
                    ? path.StartsWith(Path, StringComparison.Ordinal)
                    : path == Path || path.StartsWith(Path + "/", StringComparison.Ordinal)
            );

        private static bool MayLeaveThePath(string path) =>
            path.Contains(';')
            || path.Contains("%2f", StringComparison.OrdinalIgnoreCase)
            || path.Contains("%5c", StringComparison.OrdinalIgnoreCase)
            || path.Contains("%25", StringComparison.OrdinalIgnoreCase);
    }
}
