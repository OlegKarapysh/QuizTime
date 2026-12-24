#:sdk Microsoft.NET.Sdk.Web

// Check for background-services-003 (marked answer: b).
// Runs the question's endpoint unchanged on Kestrel (Production, a loopback port) with one keep-alive HTTP/1.1
// connection, shared by two tenants like the gateway's, in the question's two cases:
//   1. No request is running on the connection: POST /orders/42/export with X-Tenant: alpha, then wait.
//   2. A beta request is running on the connection: POST /orders/43/export with X-Tenant: alpha, then at once
//      GET /hold with X-Tenant: beta, a harness endpoint that stays open until the background read is done.
// Each run records whether the read threw (first-chance ObjectDisposedException) or what tenant was logged.
// Option a: both log alpha. Option b: run 1 throws and run 2 logs beta. Option c: both throw.
// Option d: run 1 logs alpha and run 2 logs beta. It passes only if exactly the marked option matches.
// The two-second delay is the question's; the check only waits on signals and asserts that /hold was already
// running when run 2's read happened, so it fails loudly instead of passing by luck.

using System.Collections.Concurrent;

const string marked = "b";
var events = new BlockingCollection<string>();
AppDomain.CurrentDomain.FirstChanceException += (_, e) =>
{
    // Only the header read counts: it goes through DefaultHttpRequest.
    if (e.Exception is ObjectDisposedException && Environment.StackTrace.Contains("DefaultHttpRequest"))
        events.Add($"threw {e.Exception.GetType().Name}");
};

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.Logging.AddProvider(new CaptureProvider(events));
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

// --- snippet statements ---
app.MapPost("/orders/{id:int}/export", (int id, HttpContext context, ILogger<Program> logger) =>
{
    _ = Task.Run(async () =>
    {
        await Task.Delay(TimeSpan.FromSeconds(2));
        var tenant = context.Request.Headers["X-Tenant"].ToString();
        logger.LogInformation("Exporting order {Id} for tenant {Tenant}", id, tenant);
    });

    return Results.Accepted();
});
// --- end snippet statements ---

var holdEntered = new TaskCompletionSource();
var holdRelease = new TaskCompletionSource();
app.MapGet("/hold", async () =>
{
    holdEntered.TrySetResult();
    await holdRelease.Task;
    return "held";
});

await app.StartAsync();
using var client = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = 1 }) { BaseAddress = new Uri(app.Urls.First()) };

// Run 1: nothing else on the connection when the read happens.
var accepted1 = await Send(HttpMethod.Post, "/orders/42/export", "alpha");
var run1 = Next();

// Run 2: a later request on the same connection is in progress when the read happens.
var accepted2 = await Send(HttpMethod.Post, "/orders/43/export", "alpha");
var hold = Send(HttpMethod.Get, "/hold", "beta");
await holdEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
var run2 = Next();
var holdWasRunning = !hold.IsCompleted;
holdRelease.TrySetResult();
await hold;
await app.StopAsync();

var observed = $"run 1: {run1}; run 2: {run2}";
if (accepted1 != 202 || accepted2 != 202 || !holdWasRunning)
{
    Console.Error.WriteLine($"FAIL background-services-003: export returned {accepted1} and {accepted2}, /hold running during run 2: {holdWasRunning}; expected 202, 202, True");
    return 1;
}

var results = new Dictionary<string, bool>
{
    ["a"] = run1 == "logged order 42 for alpha" && run2 == "logged order 43 for alpha",
    ["b"] = run1.StartsWith("threw") && run2 == "logged order 43 for beta",
    ["c"] = run1.StartsWith("threw") && run2.StartsWith("threw"),
    ["d"] = run1 == "logged order 42 for alpha" && run2 == "logged order 43 for beta",
};
var matching = results.Where(r => r.Value).Select(r => r.Key).ToArray();
if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL background-services-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS background-services-003: 202 both times; {observed}; only option {marked} matches");
return 0;

async Task<int> Send(HttpMethod method, string path, string tenant)
{
    using var request = new HttpRequestMessage(method, path);
    request.Headers.Add("X-Tenant", tenant);
    using var response = await client.SendAsync(request);
    await response.Content.ReadAsStringAsync();
    return (int)response.StatusCode;
}

string Next() => events.TryTake(out var item, TimeSpan.FromSeconds(10)) ? item : "nothing within 10 s";

sealed class CaptureProvider(BlockingCollection<string> events) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new CaptureLogger(categoryName == "Program" ? events : null);

    public void Dispose()
    {
    }
}

sealed class CaptureLogger(BlockingCollection<string>? events) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => events is not null;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (events is null || state is not IReadOnlyList<KeyValuePair<string, object?>> values) return;
        var id = values.FirstOrDefault(v => v.Key == "Id").Value;
        var tenant = values.FirstOrDefault(v => v.Key == "Tenant").Value;
        events.Add($"logged order {id} for {tenant}");
    }
}
