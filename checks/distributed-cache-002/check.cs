#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.Extensions.Caching.Hybrid@10.11.1
#:property PublishAot=false

// Check for distributed-cache-002 (marked answer: d).
// Starts the question's endpoints twice on Kestrel, as servers A and B, with one shared store in place of Redis. Both
// servers read the price, then A handles the PUT. Options b and c need the key to be in the shared store after that,
// and option a two entries there for the two servers. For option d the shared store must have lost the key and B must
// return the new price as soon as the key is removed on B itself.

using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

const string marked = "d";

var redis = new SharedCache();
var store = new PriceStore();
var a = await StartServerAsync();
var b = await StartServerAsync();
using var http = new HttpClient();

var before = (A: await ReadAsync(a), B: await ReadAsync(b));
var entries = redis.Keys.Count;
(await http.PutAsync($"{a.Urls.First()}/prices/7?price=12", null)).EnsureSuccessStatusCode();
var inRedis = redis.Get("price:7") is not null;
var after = (A: await ReadAsync(a), B: await ReadAsync(b));
await b.Services.GetRequiredService<HybridCache>().RemoveAsync("price:7");
var removedOnB = await ReadAsync(b);

var controls = before == ("10", "10") && after == ("12", "10");
var observed = $"before {before}; entries in the shared cache {entries}; after the PUT on A the shared cache {(inRedis ? "still has" : "no longer has")} "
    + $"the key, and the servers return {after}; once B removes the key too, it returns {removedOnB}";
var options = new Dictionary<string, bool>
{
    ["a"] = entries == 2,
    ["b"] = inRedis,
    ["c"] = inRedis,
    ["d"] = !inRedis && entries == 1 && removedOnB == "12",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL distributed-cache-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS distributed-cache-002: {observed}; only option {marked} matches");
return 0;

Task<string> ReadAsync(WebApplication server) => http.GetStringAsync($"{server.Urls.First()}/prices/7");

#pragma warning disable format
async Task<WebApplication> StartServerAsync()
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddSingleton<IDistributedCache>(redis);
    builder.Services.AddSingleton(store);
    builder.Services.AddHybridCache();
    var app = builder.Build();

// --- snippet statements ---
app.MapGet("/prices/{id:int}", async (int id, HybridCache cache, PriceStore store) =>
    await cache.GetOrCreateAsync($"price:{id}", async _ => await store.GetAsync(id)));

app.MapPut("/prices/{id:int}", async (int id, decimal price, HybridCache cache, PriceStore store) =>
{
    await store.SaveAsync(id, price);
    await cache.RemoveAsync($"price:{id}");
});
// --- end snippet statements ---

    await app.StartAsync();
    return app;
}
#pragma warning restore format

// Stands in for the database.
class PriceStore
{
    private decimal _price = 10;

    public Task<decimal> GetAsync(int id) => Task.FromResult(_price);

    public Task SaveAsync(int id, decimal price)
    {
        _price = price;
        return Task.CompletedTask;
    }
}

// Stands in for Redis: one store that every server uses. HybridCache takes any IDistributedCache as its second level
// except the framework's own in-memory one, so that one is wrapped.
class SharedCache : IDistributedCache
{
    private readonly MemoryDistributedCache _entries = new(Options.Create(new MemoryDistributedCacheOptions()));

    public HashSet<string> Keys { get; } = [];

    public byte[]? Get(string key) => _entries.Get(key);
    public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => _entries.GetAsync(key, token);
    public void Refresh(string key) => _entries.Refresh(key);
    public Task RefreshAsync(string key, CancellationToken token = default) => _entries.RefreshAsync(key, token);
    public void Remove(string key) => _entries.Remove(key);
    public Task RemoveAsync(string key, CancellationToken token = default) => _entries.RemoveAsync(key, token);
    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => SetAsync(key, value, options).Wait();

    public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
    {
        lock (Keys) Keys.Add(key);
        return _entries.SetAsync(key, value, options, token);
    }
}
