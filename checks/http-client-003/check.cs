#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for http-client-003 (marked answer: b).
// Counts the TCP connections that a Kestrel server sees for 20 calls, one after the other, with the question's method
// and with each option. The process-wide default proxy points at that server, so the question's code reaches it
// unchanged, with real connections. Only a fix for the cause brings 20 connections down to one.

using System.Collections.Concurrent;
using System.Net;

const string marked = "b";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");

var connections = new ConcurrentDictionary<string, byte>();
var app = builder.Build();
app.Run(context =>
{
    connections.TryAdd(context.Connection.Id, 0);
    return context.Response.WriteAsync("12");
});
await app.StartAsync();
HttpClient.DefaultProxy = new WebProxy(app.Urls.First());

const string url = "http://stock.shop.internal/items/";
using var shared = new HttpClient();
var question = await CountAsync(sku => StockApi.GetStockAsync(sku));
var a = await CountAsync(sku => new HttpClient().GetStringAsync($"{url}{sku}"));
var b = await CountAsync(sku => shared.GetStringAsync($"{url}{sku}"));
var c = await CountAsync(async sku =>
{
    using var http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) });
    return await http.GetStringAsync($"{url}{sku}");
});
var d = await CountAsync(async sku =>
{
    using var http = new HttpClient();
    using var response = await http.GetAsync($"{url}{sku}", HttpCompletionOption.ResponseHeadersRead);
    return await response.Content.ReadAsStringAsync();
});
await app.StopAsync();

var observed = $"connections for 20 calls: question {question}, a {a}, b {b}, c {c}, d {d}";
var options = new Dictionary<string, bool>
{
    ["a"] = question == 20 && a == 1,
    ["b"] = question == 20 && b == 1,
    ["c"] = question == 20 && c == 1,
    ["d"] = question == 20 && d == 1,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL http-client-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS http-client-003: {observed}; only option {marked} matches");
return 0;

async Task<int> CountAsync(Func<int, Task<string>> call)
{
    connections.Clear();
    for (var sku = 0; sku < 20; sku++)
    {
        await call(sku);
    }

    return connections.Count;
}

// --- snippet types ---
public static class StockApi
{
    public static async Task<string> GetStockAsync(int sku)
    {
        using var http = new HttpClient();

        return await http.GetStringAsync($"http://stock.shop.internal/items/{sku}");
    }
}
