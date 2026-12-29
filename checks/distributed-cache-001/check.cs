#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for distributed-cache-001 (marked answer: c).
// Starts the question's app twice on Kestrel, as two servers. A cart is saved on the first one and read from both a
// second later. Option b needs the cart to be gone from the server that saved it, option a a read right after a write
// that misses the cart (tried 100 times), and option d an entry on the second server that it can't use.

using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;

const string marked = "c";

var first = await StartServerAsync();
var second = await StartServerAsync();
using var http = new HttpClient();
var saved = await http.PutAsJsonAsync($"{first.Urls.First()}/carts/7", new Cart(["Lamp"]));

var misses = 0;
for (var i = 0; i < 100; i++)
{
    await http.PutAsJsonAsync($"{first.Urls.First()}/carts/{i + 100}", new Cart(["Lamp"]));
    if (!(await ReadAsync(first, i + 100)).Contains("Lamp")) misses++;
}

await Task.Delay(1000);
var onFirst = await ReadAsync(first, 7);
var onSecond = await ReadAsync(second, 7);
var rawOnFirst = await first.Services.GetRequiredService<IDistributedCache>().GetAsync("cart:7");
var rawOnSecond = await second.Services.GetRequiredService<IDistributedCache>().GetAsync("cart:7");

var controls = saved.IsSuccessStatusCode && onSecond == "404";
var observed = $"a second later the server that saved the cart returns [{onFirst}], the other one [{onSecond}] and has "
    + $"{(rawOnSecond is null ? "no entry" : "an entry")}; {misses} of 100 carts missing when read right after the write";
var options = new Dictionary<string, bool>
{
    ["a"] = misses > 0,
    ["b"] = !onFirst.Contains("Lamp"),
    ["c"] = onFirst.Contains("Lamp") && rawOnFirst is not null && rawOnSecond is null && misses == 0,
    ["d"] = rawOnSecond is not null,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL distributed-cache-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS distributed-cache-001: {observed}; only option {marked} matches");
return 0;

async Task<string> ReadAsync(WebApplication server, int id)
{
    using var response = await http.GetAsync($"{server.Urls.First()}/carts/{id}");
    return $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}".Trim();
}

#pragma warning disable format
async Task<WebApplication> StartServerAsync()
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");

// --- snippet statements ---
builder.Services.AddDistributedMemoryCache();

var app = builder.Build();

app.MapPut("/carts/{id:int}", (int id, Cart cart, IDistributedCache cache) =>
    cache.SetStringAsync($"cart:{id}", JsonSerializer.Serialize(cart)));

app.MapGet("/carts/{id:int}", async (int id, IDistributedCache cache) =>
    await cache.GetStringAsync($"cart:{id}") is { } cart
        ? Results.Text(cart, "application/json")
        : Results.NotFound());
// --- end snippet statements ---

    await app.StartAsync();
    return app;
}
#pragma warning restore format

record Cart(string[] Products);
