namespace Smolt;

/// <summary>
/// How a script's <c>Http</c> (and <c>OAuth</c>) sends requests, set as
/// <see cref="SmoltLang.Http"/>: through the host's own <see cref="HttpClient"/> (with its
/// handlers, proxy and timeouts, or a stand-in for tests), and only to the URLs
/// <paramref name="allow"/> accepts.
/// </summary>
/// <remarks>
/// With <paramref name="allow"/> and no client, redirects aren't followed: a script gets the 3xx
/// response and its <c>location</c>, and a request there is checked like any other. A client of
/// the host's follows redirects as it is set to, so the URL a response finally came from is
/// checked too, and the response refused when it isn't allowed; turn redirects off in its
/// handler (<c>AllowAutoRedirect = false</c>) so a request is never sent where it may not go.
/// </remarks>
/// <param name="client">The client to send through; null for Smolt's own.</param>
/// <param name="allow">Whether a script may send a request to a URL; null for any.</param>
public sealed class ScriptHttp(HttpClient? client = null, Func<Uri, bool>? allow = null)
{
    public HttpClient? Client { get; } = client;

    public Func<Uri, bool>? Allow { get; } = allow;
}
