#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.Extensions.Caching.Hybrid@10.11.1
#:property PublishAot=false

// Check for distributed-cache-003 (marked answer: a).
// Starts the question's endpoint on 4 Kestrel servers with one shared store in place of Redis, and sends 100 requests
// to each. The query doesn't finish before all 400 requests have arrived, as in the question. The number of runs
// decides between 4, 1 and 400. As a control, a fifth server that asks later must find the list in the shared store.

using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

const string marked = "a";

var redis = new SharedCache();
var store = new ReportStore();
var arrived = 0;
var servers = new List<WebApplication>();
for (var i = 0; i < 4; i++) servers.Add(await StartServerAsync());

using var http = new HttpClient();
var requests = servers
    .SelectMany(server => Enumerable.Range(0, 100).Select(_ => http.GetStringAsync($"{server.Urls.First()}/bestsellers")))
    .ToArray();
while (Volatile.Read(ref arrived) < requests.Length) await Task.Delay(20);
await Task.Delay(500);
store.Finish.SetResult();
var answers = await Task.WhenAll(requests);
var runs = store.Runs;

var late = await StartServerAsync();
var lateAnswer = await http.GetStringAsync($"{late.Urls.First()}/bestsellers");

var controls = answers.Length == 400 && answers.All(a => a.Contains("Lamp")) && lateAnswer.Contains("Lamp") && store.Runs == runs;
var observed = $"{answers.Length} requests on {servers.Count} servers run the query {runs} times; a server that asks later runs it {store.Runs - runs} times";
var options = new Dictionary<string, bool>
{
    ["a"] = runs == 4,
    ["b"] = runs == 1,
    ["c"] = runs == 1,
    ["d"] = runs == 400,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL distributed-cache-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS distributed-cache-003: {observed}; only option {marked} matches");
return 0;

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
    app.Use(async (context, next) =>
    {
        Interlocked.Increment(ref arrived);
        await next(context);
    });

// --- snippet statements ---
app.MapGet("/bestsellers", async (HybridCache cache, ReportStore store) =>
    await cache.GetOrCreateAsync(
        "bestsellers",
        async token => await store.QueryBestsellersAsync(token)));
// --- end snippet statements ---

    await app.StartAsync();
    return app;
}
#pragma warning restore format

// Stands in for the slow query: it finishes when the check lets it.
class ReportStore
{
    private int _runs;

    public int Runs => _runs;
    public TaskCompletionSource Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<string[]> QueryBestsellersAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _runs);
        await Finish.Task;
        return ["Lamp", "Desk"];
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
