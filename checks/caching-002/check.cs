#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:package Microsoft.Extensions.Caching.Hybrid@10.11.1

// Check for caching-002 (marked answer: d).
// Sends 50 requests at once to the question's endpoint and to each option on Kestrel, with an empty cache, and counts
// the queries. ProductDb answers only after all 50 requests have reached the app, so they really overlap.

using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.Memory;

const string marked = "d";
var minutes = TimeSpan.FromMinutes(5);

var (app, questionLoad) = CreateApp();

// --- snippet statements ---
app.MapGet("/products/{id:int}", (int id, IMemoryCache cache, ProductDb db) =>
    cache.GetOrCreateAsync($"product:{id}", entry =>
    {
        entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
        return db.LoadAsync(id);
    }));
// --- end snippet statements ---

var question = await CountQueriesAsync(app, questionLoad);
var a = await RunAsync(app => app.MapGet("/products/{id:int}", async (int id, IMemoryCache cache, ProductDb db) =>
    cache.TryGetValue($"product:{id}", out string? product) ? product : await cache.GetOrCreateAsync($"product:{id}", entry =>
    {
        entry.AbsoluteExpirationRelativeToNow = minutes;
        return db.LoadAsync(id);
    })));
var b = await RunAsync(app => app.MapGet("/products/{id:int}", (int id, IMemoryCache cache, ProductDb db) =>
    cache.GetOrCreateAsync($"product:{id}", entry =>
    {
        entry.AbsoluteExpirationRelativeToNow = minutes;
        entry.SlidingExpiration = TimeSpan.FromMinutes(1);
        return db.LoadAsync(id);
    })));
var c = await RunAsync(app => app.MapGet("/products/{id:int}", (int id, IMemoryCache cache, ProductDb db) =>
    cache.GetOrCreateAsync($"product:{id}", entry =>
    {
        entry.AbsoluteExpirationRelativeToNow = minutes;
        return db.LoadAsync(id);
    })), singleton: true);
var d = await RunAsync(app => app.MapGet("/products/{id:int}", async (int id, HybridCache cache, ProductDb db) =>
    await cache.GetOrCreateAsync($"product:{id}", async _ => await db.LoadAsync(id), new HybridCacheEntryOptions { Expiration = minutes })));

var observed = $"queries for 50 requests: question {question}, a {a}, b {b}, c {c}, d {d}";
var options = new Dictionary<string, bool>
{
    ["a"] = question == 50 && a == 1,
    ["b"] = question == 50 && b == 1,
    ["c"] = question == 50 && c == 1,
    ["d"] = question == 50 && d == 1,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL caching-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS caching-002: {observed}; only option {marked} matches");
return 0;

static async Task<int> RunAsync(Action<WebApplication> map, bool singleton = false)
{
    var (app, load) = CreateApp(singleton);
    map(app);
    return await CountQueriesAsync(app, load);
}

static (WebApplication App, Load Load) CreateApp(bool singleton = false)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddMemoryCache();
    builder.Services.AddHybridCache();
    var load = new Load();
    builder.Services.AddSingleton(load);
    builder.Services.Add(new ServiceDescriptor(typeof(ProductDb), typeof(ProductDb), singleton ? ServiceLifetime.Singleton : ServiceLifetime.Scoped));
    var app = builder.Build();
    app.Use((HttpContext context, RequestDelegate next) =>
    {
        if (Interlocked.Increment(ref load.Requests) == 50)
        {
            load.AllArrived.SetResult();
        }

        return next(context);
    });
    return (app, load);
}

static async Task<int> CountQueriesAsync(WebApplication app, Load load)
{
    await using var running = app;
    await app.StartAsync();
    using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    var bodies = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => http.GetStringAsync("/products/7")));
    return bodies.All(body => body == "Product 7") ? load.Queries : -1;
}

public class Load
{
    public int Requests;
    public int Queries;
    public TaskCompletionSource AllArrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

public class ProductDb(Load load)
{
    public async Task<string> LoadAsync(int id)
    {
        Interlocked.Increment(ref load.Queries);
        await load.AllArrived.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await Task.Delay(500);
        return $"Product {id}";
    }
}
