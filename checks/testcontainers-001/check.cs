#:package StackExchange.Redis@3.6.0
#:package Testcontainers@4.17.0
#:property PublishAot=false

// Check for testcontainers-001 (marked answer: a). Needs Docker.
// Starts the container of each option twice, as two builds on one machine do, and connects to both the way the option
// says. Each container gets a mark of its own, so that a connection to another Redis on this machine doesn't count. The
// question's code must fail with the quoted message. An option matches if both containers start and both connections
// reach their own container.

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using StackExchange.Redis;

const string marked = "a";

var question = "both start";
try
{
    await using var first = await QuestionAsync();
    await using var second = await QuestionAsync();
}
catch (Exception exception) when (exception.Message.Contains("port is already allocated") || exception.Message.Contains("address already in use"))
{
    question = "port is already allocated";
}

var suffix = Guid.NewGuid().ToString("N");
var results = new Dictionary<string, string>
{
    ["a"] = await TwiceAsync(b => b.WithPortBinding(6379, true), c => $"{c.Hostname}:{c.GetMappedPublicPort(6379)}"),
    ["b"] = await TwiceAsync(b => b.WithPortBinding(16379, 6379), _ => "localhost:16379"),
    ["c"] = await TwiceAsync(b => b.WithExposedPort(6379), _ => "localhost:6379"),
    // The suffix keeps the check away from other containers on this machine. The two builds still ask for the same name.
    ["d"] = await TwiceAsync(b => b.WithPortBinding(6379, 6379).WithName($"shop-cache-{suffix}"), _ => $"shop-cache-{suffix}:6379"),
};

var controls = question == "port is already allocated";
var observed = $"the question's code twice: {question}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));
var matching = results.Where(r => controls && r.Value == "started 2, reached 2").Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL testcontainers-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS testcontainers-001: {observed}; only option {marked} matches");
return 0;

static async Task<string> TwiceAsync(Func<ContainerBuilder, ContainerBuilder> configure, Func<IContainer, string> address)
{
    var containers = new List<IContainer>();
    var (started, reached) = (0, 0);
    try
    {
        for (var build = 1; build <= 2; build++)
        {
            var container = configure(new ContainerBuilder("redis:8.4-alpine")).Build();
            containers.Add(container);
            try
            {
                await container.StartAsync();
                started++;
            }
            catch (Exception)
            {
                continue;
            }

            await container.ExecAsync(["redis-cli", "SET", "mark", $"{build}"]);
        }

        foreach (var (container, build) in containers.Take(started).Select((c, i) => (c, i + 1)))
        {
            var options = ConfigurationOptions.Parse(address(container));
            (options.ConnectTimeout, options.ConnectRetry) = (2000, 1);
            try
            {
                await using var redis = await ConnectionMultiplexer.ConnectAsync(options);
                if (await redis.GetDatabase().StringGetAsync("mark") == $"{build}") reached++;
            }
            catch (RedisConnectionException)
            {
                // Nobody listens at this address.
            }
        }

        return $"started {started}, reached {reached}";
    }
    finally
    {
        foreach (var container in containers) await container.DisposeAsync();
    }
}

static async Task<IContainer> QuestionAsync()
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var cache = new ContainerBuilder("redis:8.4-alpine")
    .WithPortBinding(6379, 6379)
    .Build();
await cache.StartAsync();

var redis = await ConnectionMultiplexer.ConnectAsync("localhost:6379");
// --- end snippet statements ---
#pragma warning restore format
    await redis.DisposeAsync();
    return cache;
}
