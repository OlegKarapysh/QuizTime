#:sdk Microsoft.NET.Sdk.Web

// Check for middlewares-003 (marked answer: a).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port), sends GET /health,
// and works out which option the observed body and printed lines match. Passes only if exactly one
// option matches and it is the marked one.

const string marked = "a";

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
    if (context.Request.Path == "/health")
    {
        await context.Response.WriteAsync("Healthy");
        return;
    }

    await next(context);
});

app.Use(async (context, next) =>
{
    Console.WriteLine($"Request {context.Request.Path}");
    await next(context);
    Console.WriteLine($"Response {context.Response.StatusCode}");
});

app.MapGet("/health", () => "From endpoint");
// --- end snippet statements ---

await app.StartAsync();
string body;
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
    body = await client.GetStringAsync("/health");
await app.StopAsync();

Console.SetOut(stdout);
var lines = captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
var printed = lines switch
{
    [] => "none",
    ["Request /health", "Response 200"] => "both",
    _ => "other",
};
var options = new Dictionary<string, (string Body, string Printed)>
{
    ["a"] = ("Healthy", "none"),
    ["b"] = ("Healthy", "both"),
    ["c"] = ("From endpoint", "both"),
    ["d"] = ("From endpoint", "none"),
};
var matching = options.Where(o => o.Value == (body, printed)).Select(o => o.Key).ToArray();
var observed = $"body \"{body}\", printed [{string.Join(" | ", lines)}]";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL middlewares-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS middlewares-003: {observed}; only option {marked} matches");
return 0;
