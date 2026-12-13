using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using ShopRules;
using ShopRules.Scripting;

namespace ShopRules.Tests;

/// <summary>
/// The shop service in memory, with a copy of the seed data and rules of its own, so a test can
/// replace a shop's rules without affecting any other.
/// </summary>
public sealed class ShopApp : WebApplicationFactory<Program>
{
    private readonly string data = Path.Combine(
        Path.GetTempPath(),
        "smolt-shop-tests",
        Guid.NewGuid().ToString("N")
    );

    public ShopApp()
    {
        Copy(Path.Combine(AppContext.BaseDirectory, "data"), data);
    }

    public ShopScripts Scripts => Services.GetRequiredService<ShopScripts>();

    public Shop Shop(string id) => Services.GetRequiredService<ShopDirectory>().Find(id)!;

    public RulesStore Rules => Services.GetRequiredService<RulesStore>();

    /// <summary>Makes a new version of one of a shop's rules files live, as a PUT that passed its checks would.</summary>
    public void Replace(string shop, string file, string source) =>
        Scripts.Replace(Shop(shop), file, source);

    public async Task<JsonElement> QuoteAsync(string shop, object order)
    {
        HttpResponseMessage response = await CreateClient()
            .PostAsJsonAsync($"/shops/{shop}/quote", order);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public async Task<JsonElement> PlaceAsync(string shop, object order)
    {
        HttpResponseMessage response = await CreateClient()
            .PostAsJsonAsync($"/shops/{shop}/orders", order);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Data", data);
        builder.UseSetting("Scripts:Timeout", "00:00:02");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try
        {
            Directory.Delete(data, recursive: true);
        }
        catch (IOException)
        {
            // Left for the system to clear.
        }
    }

    private static void Copy(string from, string to)
    {
        foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}

public static class Json
{
    public static IReadOnlyList<string> Strings(this JsonElement element, string property) =>
        [.. element.GetProperty(property).EnumerateArray().Select(e => e.GetString()!)];

    public static decimal Number(this JsonElement element, string property) =>
        element.GetProperty(property).GetDecimal();

    public static string Text(this JsonElement element, string property) =>
        element.GetProperty(property).GetString()!;
}
