#:sdk Microsoft.NET.Sdk.Web

// Check for middlewares-012 (marked answer: a).
// Runs the question's Program.cs fragment unchanged on Kestrel (Production, a loopback port). The check's
// HttpClient plays the load balancer: every request arrives from 127.0.0.1 and carries X-Forwarded-For with
// a different client address. A startup filter adds an outermost middleware that records the
// RemoteIpAddress each request reaches the rate limiter with.
// 1. 105 sequential requests from 105 different clients, as the load balancer forwards them.
// 2. Control: 5 more requests from new clients, for which the startup filter runs UseForwardedHeaders
//    (loopback is a known proxy by default), so the partition key is the real client address.
// Each option is an outcome:
//   a: phase 1 hits 429 with RemoteIpAddress always the proxy (loopback), and the control's own
//      partitions all pass, so partitions don't share permits;
//   b: some request had a null RemoteIpAddress;
//   c: the control requests are rejected too (permits shared across partitions);
//   d: sequential requests never hit 429 (only concurrency could explain rejections).
// Passes only if exactly one option matches what was observed and it is the marked one.

using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;

const string marked = "a";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var recorder = new RemoteIpRecorder();
builder.Services.AddSingleton<IStartupFilter>(recorder);

// --- snippet statements ---
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("search", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 100,
                Window = TimeSpan.FromMinutes(1),
            }));
});

var app = builder.Build();

app.UseRateLimiter();

app.MapGet("/search", (string q) => $"Results for {q}")
    .RequireRateLimiting("search");
// --- end snippet statements ---

await app.StartAsync();
var proxied = new List<int>();
var control = new List<int>();
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
{
    for (var i = 1; i <= 105; i++)
        proxied.Add(await Search(client, $"203.0.113.{i}", control: false));

    for (var i = 1; i <= 5; i++)
        control.Add(await Search(client, $"198.51.100.{i}", control: true));
}
await app.StopAsync();

var remoteIps = recorder.RemoteIps.Take(105).ToArray();
var allLoopback = remoteIps.Length == 105 && remoteIps.All(ip => ip is not null && IPAddress.IsLoopback(ip));
var proxied429 = proxied.Count(s => s == 429);
var control429 = control.Count(s => s == 429);
var options = new Dictionary<string, bool>
{
    ["a"] = proxied429 > 0 && allLoopback && control429 == 0,
    ["b"] = remoteIps.Any(ip => ip is null),
    ["c"] = control429 > 0,
    ["d"] = proxied429 == 0,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();
var observed = $"proxied: {proxied.Count(s => s == 200)} x 200, {proxied429} x 429, RemoteIpAddress "
    + $"[{string.Join(", ", remoteIps.Select(ip => ip?.ToString() ?? "null").Distinct())}]; control: {control.Count(s => s == 200)} x 200, {control429} x 429";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL middlewares-012: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS middlewares-012: {observed}; only option {marked} matches");
return 0;

static async Task<int> Search(HttpClient client, string clientIp, bool control)
{
    using var request = new HttpRequestMessage(HttpMethod.Get, "/search?q=books");
    request.Headers.Add("X-Forwarded-For", clientIp);
    request.Headers.Add("X-Forwarded-Proto", "https");
    if (control)
        request.Headers.Add("X-Check-Control", "1");

    using var response = await client.SendAsync(request);
    return (int)response.StatusCode;
}

sealed class RemoteIpRecorder : IStartupFilter
{
    public List<IPAddress?> RemoteIps { get; } = [];

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.UseWhen(
            context => context.Request.Headers.ContainsKey("X-Check-Control"),
            branch => branch.UseForwardedHeaders(new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor }));
        app.Use(async (context, inner) =>
        {
            lock (RemoteIps)
                RemoteIps.Add(context.Connection.RemoteIpAddress);
            await inner(context);
        });
        next(app);
    };
}
