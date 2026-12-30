#:package StackExchange.Redis@3.6.0
#:package Testcontainers.Redis@4.17.0
#:property PublishAot=false

// Check for redis-002 (marked answer: a). Needs Docker.
// Starts Redis 8.4 with the question's setting and once with the addition of each option, but with 6 MB of memory, so
// that it's full quickly. Then it writes 15 MB of entries that expire after 24 hours. The question's Redis must refuse
// a write with the quoted error and still answer reads. An option matches if all writes succeed. As a control, a
// volatile policy must work too, because every entry has an expiry.

using StackExchange.Redis;
using Testcontainers.Redis;

const string marked = "a";

var question = FillAsync();
var volatileLru = FillAsync("--maxmemory-policy", "volatile-lru");
var options = new Dictionary<string, Task<string>>
{
    ["a"] = FillAsync("--maxmemory-policy", "allkeys-lru"),
    ["b"] = FillAsync("--activedefrag", "yes"),
    ["c"] = FillAsync("--lazyfree-lazy-expire", "yes"),
    ["d"] = FillAsync("--save", ""),
};
await Task.WhenAll([question, volatileLru, .. options.Values]);

var controls = question.Result == "write refused, reads work" && volatileLru.Result == "all writes succeed";
var observed = $"the question's command: {question.Result}; volatile-lru: {volatileLru.Result}; " + string.Join("; ", options.Select(o => $"{o.Key}: {o.Value.Result}"));
var matching = options.Where(o => controls && o.Value.Result == "all writes succeed").Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL redis-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS redis-002: {observed}; only option {marked} matches");
return 0;

static async Task<string> FillAsync(params string[] setting)
{
    await using var container = new RedisBuilder("redis:8.4-alpine").WithCommand(["--maxmemory", "6mb", .. setting]).Build();
    await container.StartAsync();
    await using var redis = await ConnectionMultiplexer.ConnectAsync(container.GetConnectionString());
    var db = redis.GetDatabase();
    var page = new string('x', 10_000);
    try
    {
        for (var number = 0; number < 1500; number++) await db.StringSetAsync($"page:{number}", page, TimeSpan.FromHours(24));
        return "all writes succeed";
    }
    catch (RedisServerException exception) when (exception.Message.Contains("OOM command not allowed when used memory > 'maxmemory'"))
    {
        return await db.StringGetAsync("page:0") == page ? "write refused, reads work" : "write refused, reads fail";
    }
}
