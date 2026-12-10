using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace Smolt.Tests;

/// <summary>A web server on a free local port for scripts under test to call.</summary>
public sealed class WebServer : IDisposable
{
    private readonly WebApplication app;

    private WebServer(WebApplication app, string url)
    {
        this.app = app;
        Url = url;
    }

    /// <summary>Where the server is, such as http://127.0.0.1:50123, with no slash at the end.</summary>
    public string Url { get; }

    public static WebServer Start(Action<WebApplication> routes)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        WebApplication app = builder.Build();
        routes(app);
        app.StartAsync().GetAwaiter().GetResult();
        return new WebServer(app, app.Urls.First().TrimEnd('/'));
    }

    public void Dispose()
    {
        app.StopAsync().GetAwaiter().GetResult();
        ((IDisposable)app).Dispose();
    }
}
