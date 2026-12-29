#:package Microsoft.Extensions.TimeProvider.Testing@10.0.0
#:package xunit.v3.assert@4.0.4
#:property PublishAot=false

// Check for unit-testing-002 (marked answer: c).
// Runs the question's test and stops waiting after three seconds: it must not be finished. d would need it to finish
// when Advance runs after the delay has started, a when nothing awaits the result in between, and b needs a delay
// that gets the provider to stay open. The same class with the provider passed to Task.Delay must finish at once.

using Microsoft.Extensions.Time.Testing;
using Xunit;

const string marked = "c";

var limit = TimeSpan.FromSeconds(3);
var questionApi = new StubApi();
var questionFinished = await FinishesAsync(TestAsync(questionApi));

// The question's test again, with a second Advance after the delay has surely started, and nothing awaiting the result.
var api = new StubApi();
var clock = new FakeTimeProvider();
var again = new StockPoller(api, clock).WaitForStockAsync(7);
await Task.Delay(200);
clock.Advance(TimeSpan.FromMinutes(5));
var secondAdvance = await FinishesAsync(again);

// The poller with the provider passed to Task.Delay, once awaited right away and once with a single Advance.
api = new StubApi();
clock = new FakeTimeProvider();
var fixedPoller = new FixedPoller(api, clock).WaitForStockAsync(7);
clock.Advance(TimeSpan.FromMinutes(5));
var fixedFinished = await FinishesAsync(fixedPoller);

// The question's poller must have asked once and be waiting in its delay; the fixed one must have asked twice.
var controls = !questionFinished && questionApi.Calls == 1 && api.Calls == 2;
var observed = $"the question's test finishes within {limit.TotalSeconds} seconds: {questionFinished}; with Advance after the delay has started "
    + $"and no await: {secondAdvance}; with the provider passed to Task.Delay: {fixedFinished}";
var options = new Dictionary<string, bool>
{
    ["a"] = secondAdvance,
    ["b"] = !fixedFinished,
    ["c"] = fixedFinished && !secondAdvance,
    ["d"] = secondAdvance,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL unit-testing-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS unit-testing-002: {observed}; only option {marked} matches");
return 0;

async Task<bool> FinishesAsync(Task task) => await Task.WhenAny(task, Task.Delay(limit)) == task;

#pragma warning disable format
async Task TestAsync(IStockApi api)
{
// --- snippet statements ---
var time = new FakeTimeProvider();
var waiting = new StockPoller(api, time).WaitForStockAsync(7);
time.Advance(TimeSpan.FromMinutes(5));
Assert.Equal(3, await waiting);
// --- end snippet statements ---
}
#pragma warning restore format

interface IStockApi
{
    Task<int> GetCountAsync(int productId);
}

class StubApi : IStockApi
{
    public int Calls { get; private set; }

    public Task<int> GetCountAsync(int productId) => Task.FromResult(++Calls == 1 ? 0 : 3);
}

class FixedPoller(IStockApi api, TimeProvider time)
{
    public DateTimeOffset LastChecked { get; private set; }

    public async Task<int> WaitForStockAsync(int productId)
    {
        while (true)
        {
            var count = await api.GetCountAsync(productId);
            LastChecked = time.GetUtcNow();
            if (count > 0) return count;
            await Task.Delay(TimeSpan.FromMinutes(5), time);
        }
    }
}

// --- snippet types ---
class StockPoller(IStockApi api, TimeProvider time)
{
    public DateTimeOffset LastChecked { get; private set; }

    public async Task<int> WaitForStockAsync(int productId)
    {
        while (true)
        {
            var count = await api.GetCountAsync(productId);
            LastChecked = time.GetUtcNow();
            if (count > 0) return count;
            await Task.Delay(TimeSpan.FromMinutes(5));
        }
    }
}
