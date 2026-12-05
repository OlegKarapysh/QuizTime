#:sdk Microsoft.NET.Sdk.Web

// Check for middlewares-008 (marked answer: a).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port), sends GET /orders/8,
// and works out which option the status and the X-Status-Seen header match. Passes only if exactly one
// option matches and it is the marked one.

const string marked = "a";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

// --- snippet statements ---
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers["X-Status-Seen"] = $"{context.Response.StatusCode}";
        return Task.CompletedTask;
    });

    await next(context);
});

app.MapGet("/orders/{id:int}", (int id) =>
    id == 7 ? Results.Ok(new { id }) : Results.NotFound());
// --- end snippet statements ---

await app.StartAsync();
int status;
string? seen;
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
{
    using var response = await client.GetAsync("/orders/8");
    status = (int)response.StatusCode;
    seen = response.Headers.TryGetValues("X-Status-Seen", out var values) ? string.Join(",", values) : null;
}
await app.StopAsync();

var options = new Dictionary<string, (int Status, string? Seen)>
{
    ["a"] = (404, "404"),
    ["b"] = (404, "200"),
    ["c"] = (404, null),
    ["d"] = (500, null),
};
var matching = options.Where(o => o.Value == (status, seen)).Select(o => o.Key).ToArray();
var observed = $"status {status}, X-Status-Seen {seen ?? "absent"}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL middlewares-008: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS middlewares-008: {observed}; only option {marked} matches");
return 0;
