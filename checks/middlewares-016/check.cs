#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for middlewares-016 (marked answer: a).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port) and sends GET /orders. `clock` is a
// manual TimeProvider that moves only when tenants, audit or orders advance it by the time the comments give, so the
// result doesn't depend on real time. Passes only if exactly one option matches the printed line and it is the marked one.
// It also asserts that all three calls ran (540 ms in total). StopAsync waits for the request to finish, audit included.

var options = new Dictionary<string, string>
{
    ["a"] = "Took 40 ms",
    ["b"] = "Took 240 ms",
    ["c"] = "Took 340 ms",
    ["d"] = "Took 540 ms",
};
const string marked = "a";

var clock = new ManualClock();
var tenants = new Tenants(clock);
var audit = new Audit(clock);
var orders = new Orders(clock);

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
app.Use(async (context, next) =>
{
    await tenants.LoadAsync(context); // 300 ms
    await next(context);
    await audit.SaveAsync(context); // 200 ms
});

app.Use(async (context, next) =>
{
    var start = clock.GetTimestamp();
    await next(context);
    Console.WriteLine($"Took {clock.GetElapsedTime(start).TotalMilliseconds} ms");
});

app.MapGet("/orders", async () => await orders.ListAsync()); // 40 ms
// --- end snippet statements ---

await app.StartAsync();
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
    (await client.GetAsync("/orders")).EnsureSuccessStatusCode();
await app.StopAsync();

Console.SetOut(stdout);
var printed = captured.ToString().Trim();
var total = clock.GetTimestamp();
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked] || total != 540)
{
    Console.Error.WriteLine($"FAIL middlewares-016: printed \"{printed}\"; whole pipeline {total} ms, expected 540; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS middlewares-016: printed \"{printed}\" of {total} ms in the whole pipeline, only option {marked} matches");
return 0;

/// <summary>Time in whole milliseconds that moves only when a fake service advances it.</summary>
sealed class ManualClock : TimeProvider
{
    private long _milliseconds;

    public override long TimestampFrequency => 1000;

    public override long GetTimestamp() => Interlocked.Read(ref _milliseconds);

    public async Task AdvanceAsync(int milliseconds)
    {
        await Task.Yield();
        Interlocked.Add(ref _milliseconds, milliseconds);
    }
}

sealed class Tenants(ManualClock clock)
{
    public Task LoadAsync(HttpContext _) => clock.AdvanceAsync(300);
}

sealed class Audit(ManualClock clock)
{
    public Task SaveAsync(HttpContext _) => clock.AdvanceAsync(200);
}

sealed class Orders(ManualClock clock)
{
    public async Task<string[]> ListAsync()
    {
        await clock.AdvanceAsync(40);
        return ["O-1"];
    }
}
