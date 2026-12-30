#:package StackExchange.Redis@3.6.0
#:package Testcontainers@4.17.0
#:property PublishAot=false

// Check for testcontainers-002 (marked answer: c). Needs Docker.
// Runs the question's code with an image that stands in for the API and has redis-cli. The test writes a mark through
// the mapped port. Then the API's container looks for the mark at the host and port of each option, so that no other
// Redis counts. An option matches if the API finds the mark. As a control, the host must be 127.0.0.1, as the question
// says.

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using StackExchange.Redis;

const string marked = "c";

const string apiImage = "redis:8.4-alpine";
var (redisHost, redisPort) = ("cache", "6379");

// --- snippet statements ---
await using var network = new NetworkBuilder().Build();
await using var cache = new ContainerBuilder("redis:8.4-alpine")
    .WithNetwork(network)
    .WithNetworkAliases("cache")
    .WithPortBinding(6379, true)
    .Build();
await cache.StartAsync();

await using var api = new ContainerBuilder(apiImage)
    .WithNetwork(network)
    .WithEnvironment("Redis__Host", redisHost)
    .WithEnvironment("Redis__Port", redisPort)
    .Build();
await api.StartAsync();
// --- end snippet statements ---

var mappedPort = $"{cache.GetMappedPublicPort(6379)}";
await using (var redis = await ConnectionMultiplexer.ConnectAsync($"{cache.Hostname}:{mappedPort}"))
{
    await redis.GetDatabase().StringSetAsync("mark", "the shop's cache");
}

var results = new Dictionary<string, bool>
{
    ["a"] = await ReachesAsync(cache.Hostname, mappedPort),
    ["b"] = await ReachesAsync(cache.Hostname, "6379"),
    ["c"] = await ReachesAsync("cache", "6379"),
    ["d"] = await ReachesAsync("cache", mappedPort),
};

var controls = cache.Hostname == "127.0.0.1";
var observed = $"the test writes through {cache.Hostname} and the mapped port; the API reaches the cache with " +
    string.Join(", ", results.Select(r => $"{r.Key}: {r.Value}"));
var matching = results.Where(r => controls && r.Value).Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL testcontainers-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS testcontainers-002: {observed}; only option {marked} matches");
return 0;

async Task<bool> ReachesAsync(string host, string port)
{
    var result = await api.ExecAsync(["timeout", "5", "redis-cli", "-h", host, "-p", port, "GET", "mark"]);
    return result.Stdout.Trim() == "the shop's cache";
}
