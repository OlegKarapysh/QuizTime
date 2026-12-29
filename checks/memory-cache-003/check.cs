#:package Microsoft.Extensions.Caching.Memory@10.0.16

// Check for memory-cache-003 (marked answer: c).
// Runs the question's code unchanged with a clock that the check moves through the night, and reads the rates at 06:00.
// That clock can't fire a real timer, so a second cache on the real clock, with a lifetime of 200 ms and a scan frequency
// of 100 ms, is left alone for 2 seconds and then read. An option matches only if both caches behave as it says. As a
// control, an entry with an expiration token of 200 ms must run its callback while its cache isn't used.

using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;
using Microsoft.Extensions.Primitives;

const string marked = "c";

var clock = new ManualClock();
using var cache = new MemoryCache(new MemoryCacheOptions { Clock = clock });
var rates = new Dictionary<string, decimal> { ["EUR"] = 1 };
var reloads = 0;

Task ReloadAsync()
{
    Interlocked.Increment(ref reloads);
    return Task.CompletedTask;
}

// --- snippet statements ---
cache.Set("rates", rates, new MemoryCacheEntryOptions()
    .SetAbsoluteExpiration(TimeSpan.FromMinutes(5))
    .RegisterPostEvictionCallback((_, _, _, _) => _ = ReloadAsync()));
// --- end snippet statements ---

var realRuns = 0;
using var real = new MemoryCache(new MemoryCacheOptions { ExpirationScanFrequency = TimeSpan.FromMilliseconds(100) });
real.Set("rates", rates, new MemoryCacheEntryOptions()
    .SetAbsoluteExpiration(TimeSpan.FromMilliseconds(200))
    .RegisterPostEvictionCallback((_, _, _, _) => Interlocked.Increment(ref realRuns)));

var tokenRuns = 0;
using var withToken = new MemoryCache(new MemoryCacheOptions());
using var source = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
withToken.Set("rates", rates, new MemoryCacheEntryOptions()
    .AddExpirationToken(new CancellationChangeToken(source.Token))
    .RegisterPostEvictionCallback((_, _, _, _) => Interlocked.Increment(ref tokenRuns)));

clock.UtcNow = clock.UtcNow.AddMinutes(5);
await Task.Delay(500);
var at2305 = reloads;
clock.UtcNow = clock.UtcNow.AddMinutes(1);
await Task.Delay(500);
var at2306 = reloads;
clock.UtcNow = clock.UtcNow.AddHours(6).AddMinutes(53);
await Task.Delay(1000);
var before = (Night: reloads, Real: realRuns);
clock.UtcNow = clock.UtcNow.AddMinutes(1);
var found = cache.TryGetValue("rates", out _) || real.TryGetValue("rates", out _);
for (var i = 0; i < 100 && (reloads == 0 || realRuns == 0); i++) await Task.Delay(50);

var after = (Night: reloads, Real: realRuns);
var controls = tokenRuns == 1 && !found && clock.UtcNow.TimeOfDay == TimeSpan.FromHours(6);
var observed = $"callback runs by 23:05 {at2305}, by 23:06 {at2306}, by 05:59 {before.Night}, after the read at 06:00 {after.Night}; "
    + $"real clock: {before.Real} while unused, {after.Real} after a read; with a token {tokenRuns} while unused";
var options = new Dictionary<string, bool>
{
    ["a"] = at2305 == 1 && before.Real == 1,
    ["b"] = at2305 == 0 && at2306 == 1 && before.Real == 1,
    ["c"] = before == (0, 0) && after == (1, 1),
    ["d"] = after == (0, 0),
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL memory-cache-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS memory-cache-003: {observed}; only option {marked} matches");
return 0;

class ManualClock : ISystemClock
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 1, 23, 0, 0, TimeSpan.Zero);
}
