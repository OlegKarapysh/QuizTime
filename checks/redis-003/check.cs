#:package StackExchange.Redis@3.6.0
#:package Testcontainers.Redis@4.17.0
#:property PublishAot=false

// Check for redis-003 (marked answer: b). Needs Docker.
// Replays the night with the question's code against Redis 8.4. Only the 35 seconds until B starts are shortened: the
// check lets A's lock expire early. Option a needs B's lock to have less than its own 30 seconds, option b needs the
// lock to be there before A is done and gone afterwards, option c needs two of many simultaneous writes with
// When.NotExists to succeed, and option d needs a second worker to get past an existing lock. As controls, C must start
// in the replay, and must not start when A releases its lock only if it still holds its own value.

using StackExchange.Redis;
using Testcontainers.Redis;

const string marked = "b";

await using var container = new RedisBuilder("redis:8.4-alpine").Build();
await container.StartAsync();
await using var redis = await ConnectionMultiplexer.ConnectAsync(container.GetConnectionString());
var db = redis.GetDatabase();

var question = await ReplayAsync((work, _) => QuestionAsync(db, work));
var lockRelease = await ReplayAsync(async (work, token) =>
{
    if (!await db.LockTakeAsync("lock:invoices", token, TimeSpan.FromSeconds(30))) return;
    await work();
    await db.LockReleaseAsync("lock:invoices", token);
});
var compareAndDelete = await ReplayAsync(async (work, token) =>
{
    if (!await db.StringSetAsync("lock:invoices", token, TimeSpan.FromSeconds(30), When.NotExists)) return;
    await work();
    await db.ExecuteAsync("DELEX", "lock:invoices", "IFEQ", token);
});

var mostWinners = 0;
for (var round = 0; round < 20; round++)
{
    await db.KeyDeleteAsync("race");
    var writes = await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => Task.Run(() => db.StringSetAsync("race", "1", TimeSpan.FromSeconds(30), When.NotExists))));
    mostWinners = Math.Max(mostWinners, writes.Count(won => won));
}

var controls = question.CStarts && !lockRelease.CStarts && !compareAndDelete.CStarts;
var matching = new Dictionary<string, bool>
{
    ["a"] = question.BExpiry < TimeSpan.FromSeconds(28),
    ["b"] = question.LockBeforeADone && !question.LockAfterADone,
    ["c"] = mostWinners != 1,
    ["d"] = question.OtherStartsBeforeADone,
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"B's lock lasts {question.BExpiry?.TotalSeconds:0} seconds; before A is done, the lock exists: {question.LockBeforeADone}, and another worker starts: {question.OtherStartsBeforeADone}; " +
    $"after A is done, the lock exists: {question.LockAfterADone}, and C starts: {question.CStarts}; winners of 200 simultaneous writes: {mostWinners}; " +
    $"C starts with LockReleaseAsync: {lockRelease.CStarts}, with DELEX IFEQ: {compareAndDelete.CStarts}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL redis-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS redis-003: {observed}; only option {marked} matches");
return 0;

async Task<Night> ReplayAsync(Func<Func<Task>, string, Task> worker)
{
    await db.KeyDeleteAsync("lock:invoices");
    var (aIsDone, bIsDone, bStarted) = (new TaskCompletionSource(), new TaskCompletionSource(), new TaskCompletionSource());

    var a = worker(() => aIsDone.Task, "a");
    while (!await db.KeyExistsAsync("lock:invoices")) await Task.Delay(10);
    await db.KeyExpireAsync("lock:invoices", TimeSpan.FromMilliseconds(50));
    while (await db.KeyExistsAsync("lock:invoices")) await Task.Delay(10);

    var b = worker(() => { bStarted.SetResult(); return bIsDone.Task; }, "b");
    await bStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
    var bExpiry = await db.KeyTimeToLiveAsync("lock:invoices");
    var lockBefore = await db.KeyExistsAsync("lock:invoices");
    var otherStarts = await StartsAsync("other");

    aIsDone.SetResult();
    await a;
    var lockAfter = await db.KeyExistsAsync("lock:invoices");
    var cStarts = await StartsAsync("c");

    bIsDone.SetResult();
    await b;
    return new Night(bExpiry, lockBefore, otherStarts, lockAfter, cStarts);

    async Task<bool> StartsAsync(string token)
    {
        var started = false;
        await worker(() => { started = true; return Task.CompletedTask; }, token);
        return started;
    }
}

static async Task QuestionAsync(IDatabase db, Func<Task> CreateInvoicesAsync)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
if (!await db.StringSetAsync("lock:invoices", "1", TimeSpan.FromSeconds(30), When.NotExists))
    return;

try
{
    await CreateInvoicesAsync();
}
finally
{
    await db.KeyDeleteAsync("lock:invoices");
}
// --- end snippet statements ---
#pragma warning restore format
}

sealed record Night(TimeSpan? BExpiry, bool LockBeforeADone, bool OtherStartsBeforeADone, bool LockAfterADone, bool CStarts);
