#:package StackExchange.Redis@3.6.0
#:package Testcontainers.Redis@4.17.0
#:property PublishAot=false

// Check for redis-001 (marked answer: d). Needs Docker.
// Runs the question's code against Redis 8.4 and reads the expiry after each write. Option a needs a new expiry after
// the second write, option b needs an expired key that nobody reads to stay, and option c needs the first value to
// exist beside the second. Option d needs the expiry to be there after the first write and gone after the second. As
// controls, a write with keepTtl and an INCR must keep the expiry.

using StackExchange.Redis;
using Testcontainers.Redis;

const string marked = "d";

await using var container = new RedisBuilder("redis:8.4-alpine").Build();
await container.StartAsync();
await using var redis = await ConnectionMultiplexer.ConnectAsync(container.GetConnectionString());
var db = redis.GetDatabase();

const int id = 17;
const string newCart = "1 lamp";
const string changedCart = "2 lamps";

await db.StringSetAsync("cart:unchanged", newCart, TimeSpan.FromMinutes(30));
var expiryAfterFirstWrite = await db.KeyTimeToLiveAsync("cart:unchanged");

// --- snippet statements ---
// The customer opens a new cart.
await db.StringSetAsync($"cart:{id}", newCart, TimeSpan.FromMinutes(30));

// The customer changes the cart.
await db.StringSetAsync($"cart:{id}", changedCart);
// --- end snippet statements ---

var expiryAfterSecondWrite = await db.KeyTimeToLiveAsync($"cart:{id}");
var value = await db.StringGetAsync($"cart:{id}");
var keys = (long)await db.ExecuteAsync("DBSIZE");

await db.StringSetAsync("kept", newCart, TimeSpan.FromMinutes(30));
await db.StringSetAsync("kept", changedCart, expiry: null, keepTtl: true);
await db.StringSetAsync("counter", 1, TimeSpan.FromMinutes(30));
await db.StringIncrementAsync("counter");
var keepTtl = await db.KeyTimeToLiveAsync("kept") is not null;
var increment = await db.KeyTimeToLiveAsync("counter") is not null;

// DBSIZE counts an expired key until Redis has removed it, and it doesn't read the key.
var before = (long)await db.ExecuteAsync("DBSIZE");
await db.StringSetAsync("unread", newCart, TimeSpan.FromMilliseconds(500));
var unreadRemoved = false;
for (var attempt = 0; attempt < 40 && !unreadRemoved; attempt++)
{
    await Task.Delay(250);
    unreadRemoved = (long)await db.ExecuteAsync("DBSIZE") == before;
}

var controls = keepTtl && increment;
var matching = new Dictionary<string, bool>
{
    ["a"] = expiryAfterSecondWrite > TimeSpan.FromMinutes(29),
    ["b"] = !unreadRemoved,
    ["c"] = keys != 2 || value != changedCart,
    ["d"] = expiryAfterFirstWrite > TimeSpan.FromMinutes(29) && expiryAfterSecondWrite is null,
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"expiry after the first write: {expiryAfterFirstWrite?.ToString(@"mm\:ss") ?? "none"}, after the second: {expiryAfterSecondWrite?.ToString(@"mm\:ss") ?? "none"}; " +
    $"keys for two carts: {keys}; keepTtl keeps it: {keepTtl}; INCR keeps it: {increment}; an unread expired key is removed: {unreadRemoved}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL redis-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS redis-001: {observed}; only option {marked} matches");
return 0;
