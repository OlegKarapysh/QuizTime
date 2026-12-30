#:package StackExchange.Redis@3.6.0
#:package Testcontainers.Redis@4.17.0
#:property PublishAot=false

// Check for redis-004 (marked answer: c). Needs Docker.
// Sells from three servers, each with a Redis connection of its own, until the stock of 100 is gone. In every round, 300
// requests arrive at the same time. The question's code must sell more than 100 in at least one of 20 rounds. An option
// matches if it sells exactly 100 in every round.

using StackExchange.Redis;
using Testcontainers.Redis;

const string marked = "c";

await using var container = new RedisBuilder("redis:8.4-alpine").Build();
await container.StartAsync();
var servers = new List<Server>();
for (var number = 0; number < 3; number++)
    servers.Add(new Server(await ConnectionMultiplexer.ConnectAsync(container.GetConnectionString()), new SemaphoreSlim(1)));

var question = await SellAsync(server => QuestionAsync(server.Redis.GetDatabase()));
var results = new Dictionary<string, (int Least, int Most)>
{
    ["a"] = await SellAsync(async server =>
    {
        await server.OneAtATime.WaitAsync();
        try
        {
            return await QuestionAsync(server.Redis.GetDatabase());
        }
        finally
        {
            server.OneAtATime.Release();
        }
    }),
    ["b"] = await SellAsync(async server =>
    {
        var db = server.Redis.GetDatabase();
        var left = (int)await db.StringGetAsync("stock:sku-1", CommandFlags.DemandMaster);
        if (left <= 0) return false;

        await db.StringSetAsync("stock:sku-1", left - 1);
        return true;
    }),
    ["c"] = await SellAsync(async server => await server.Redis.GetDatabase().StringDecrementAsync("stock:sku-1") >= 0),
    ["d"] = await SellAsync(async server =>
    {
        var db = server.Redis.GetDatabase();
        var left = (int)await db.StringGetAsync("stock:sku-1");
        if (left <= 0) return false;

        await db.StringSetAsync("stock:sku-1", left - 1);
        return (int)await db.StringGetAsync("stock:sku-1") == left - 1;
    }),
};
foreach (var server in servers) await server.Redis.DisposeAsync();

var controls = question.Most > 100;
var observed = $"most sold from a stock of 100: {question.Most} with the question's code; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value.Most}"));
var matching = results.Where(r => controls && r.Value == (100, 100)).Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL redis-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS redis-004: {observed}; only option {marked} matches");
return 0;

async Task<(int Least, int Most)> SellAsync(Func<Server, Task<bool>> sellOne)
{
    var rounds = new List<int>();
    for (var round = 0; round < 20; round++)
    {
        await servers[0].Redis.GetDatabase().StringSetAsync("stock:sku-1", 100);
        var sold = await Task.WhenAll(Enumerable.Range(0, 300).Select(request => Task.Run(() => sellOne(servers[request % 3]))));
        rounds.Add(sold.Count(yes => yes));
    }

    return (rounds.Min(), rounds.Max());
}

static async Task<bool> QuestionAsync(IDatabase db)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var left = (int)await db.StringGetAsync("stock:sku-1");
if (left <= 0) return false;

await db.StringSetAsync("stock:sku-1", left - 1);
return true;
// --- end snippet statements ---
#pragma warning restore format
}

sealed record Server(ConnectionMultiplexer Redis, SemaphoreSlim OneAtATime);
