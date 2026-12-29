#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for memory-cache-001 (marked answer: d).
// Runs the question's endpoint unchanged on Kestrel (Production) with a clock that the check moves, and one endpoint per
// option. The price changes after the first request. Then the bestseller is requested every 15 seconds for two hours of
// that clock. An option matches if no request more than ten minutes after the change still gets the old price. With the
// question's code the bestseller must stay old, and a product that rests for ten minutes must be loaded again.

using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;

const string marked = "d";

var clock = new ManualClock();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddMemoryCache(options => options.Clock = clock);
builder.Services.AddSingleton<PriceDb>();
await using var app = builder.Build();
var prices = app.Services.GetRequiredService<PriceDb>();

// --- snippet statements ---
app.MapGet("/prices/{id:int}", (int id, IMemoryCache cache, PriceDb db) =>
    cache.GetOrCreateAsync($"price:{id}", entry =>
    {
        entry.SlidingExpiration = TimeSpan.FromMinutes(10);
        return db.LoadAsync(id);
    }));
// --- end snippet statements ---

app.MapGet("/a/{id:int}", (int id, IMemoryCache cache, PriceDb db) =>
    cache.GetOrCreateAsync($"a:{id}", entry =>
    {
        entry.SlidingExpiration = TimeSpan.FromMinutes(1);
        return db.LoadAsync(id);
    }));

app.MapGet("/b/{id:int}", (int id, IMemoryCache cache, PriceDb db) =>
    cache.GetOrCreateAsync($"b:{id}", entry =>
    {
        entry.SlidingExpiration = TimeSpan.FromMinutes(10);
        entry.Priority = CacheItemPriority.Low;
        return db.LoadAsync(id);
    }));

app.MapGet("/c/{id:int}", async (int id, IMemoryCache cache, PriceDb db) =>
    cache.TryGetValue($"c:{id}", out decimal price)
        ? price
        : await cache.GetOrCreateAsync($"c:{id}", entry =>
        {
            entry.SlidingExpiration = TimeSpan.FromMinutes(10);
            return db.LoadAsync(id);
        }));

app.MapGet("/d/{id:int}", (int id, IMemoryCache cache, PriceDb db) =>
    cache.GetOrCreateAsync($"d:{id}", entry =>
    {
        entry.SlidingExpiration = TimeSpan.FromMinutes(10);
        entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
        return db.LoadAsync(id);
    }));

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var question = await OldForAsync("/prices", TimeSpan.FromSeconds(15));
var rare = await OldForAsync("/prices", TimeSpan.FromMinutes(11));
var results = new Dictionary<string, double>();
foreach (var id in new[] { "a", "b", "c", "d" }) results[id] = await OldForAsync($"/{id}", TimeSpan.FromSeconds(15));
await app.StopAsync();

var controls = question == 120 && rare == 0;
var observed = $"minutes with the old price: question {question}, rarely viewed {rare}, " + string.Join(", ", results.Select(r => $"{r.Key} {r.Value}"));
var matching = results.Where(r => controls && r.Value <= 10).Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL memory-cache-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS memory-cache-001: {observed}; only option {marked} matches");
return 0;

// How long after the change the old price was last returned, over two hours. Every call uses a product of its own.
async Task<double> OldForAsync(string path, TimeSpan every)
{
    var id = ++prices.LastId;
    prices.Current = 100;
    await client.GetStringAsync($"{path}/{id}");
    prices.Current = 90;

    var last = TimeSpan.Zero;
    for (var passed = every; passed <= TimeSpan.FromHours(2); passed += every)
    {
        clock.UtcNow += every;
        if (await client.GetStringAsync($"{path}/{id}") == "100") last = passed;
    }

    return last.TotalMinutes;
}

class PriceDb
{
    public decimal Current { get; set; }
    public int LastId { get; set; }

    public Task<decimal> LoadAsync(int id) => Task.FromResult(Current);
}

class ManualClock : ISystemClock
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
}
