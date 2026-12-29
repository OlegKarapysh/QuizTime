#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for memory-cache-002 (marked answers: a, c).
// Runs the question's registration unchanged and tries each statement on the cache from the container: an entry without a
// size, a 1 MB object with size 1, 1000 such entries, and one more when the cache is full. Statement d is true only if
// the new entry is in the cache and exactly the least recently used one is gone.

using Microsoft.Extensions.Caching.Memory;

string[] marked = ["a", "c"];

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });

// --- snippet statements ---
builder.Services.AddMemoryCache(options => options.SizeLimit = 1000);
// --- end snippet statements ---

await using var app = builder.Build();
var cache = app.Services.GetRequiredService<IMemoryCache>();

var error = "none";
try
{
    var rates = new Dictionary<string, decimal> { ["EUR"] = 1 };
    cache.Set("rates", rates);
}
catch (InvalidOperationException e)
{
    error = e.Message;
}

var one = new MemoryCacheEntryOptions { Size = 1 };
cache.Set("large", new byte[1_000_000], one);
for (var i = 1; i < 1000; i++) cache.Set(i, i, one);
var largeStored = cache.TryGetValue("large", out byte[]? large) && large!.Length == 1_000_000;
var stored = Enumerable.Range(1, 999).Count(i => cache.TryGetValue(i, out _));
var full = largeStored && stored == 999;

// Nothing has been removed yet, so entry 1 is the least recently used one now ("large" was read before it).
cache.TryGetValue("large", out _);
cache.Set("new", 0, one);
var newStored = cache.TryGetValue("new", out _);
var oldestGone = !cache.TryGetValue(1, out _);

var observed = $"without a size: {error}; 1 MB and 999 numbers of size 1 stored: {full}; added when full: {(newStored ? "stored" : "not stored")}";
var statements = new Dictionary<string, bool>
{
    ["a"] = error.Contains("must specify a value for Size"),
    ["b"] = !largeStored,
    ["c"] = full,
    ["d"] = full && newStored && oldestGone,
};
var matching = statements.Where(s => s.Value).Select(s => s.Key).ToArray();

if (!matching.SequenceEqual(marked))
{
    Console.Error.WriteLine($"FAIL memory-cache-002: {observed}; true statements [{string.Join(", ", matching)}]; marked [{string.Join(", ", marked)}]");
    return 1;
}

Console.WriteLine($"PASS memory-cache-002: {observed}; exactly the marked statements [{string.Join(", ", marked)}] are true");
return 0;
