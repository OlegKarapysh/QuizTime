#:sdk Microsoft.NET.Sdk.Web

// Check for middlewares-006 (marked answer: b).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port), sends GET /orders,
// and passes only if exactly one option matches the printed lines and it is the marked one.

var options = new Dictionary<string, string>
{
    ["a"] = "Before: True, After: True",
    ["b"] = "Before: False, After: True",
    ["c"] = "Before: False, After: False",
    ["d"] = "Before: True, After: False",
};
const string marked = "b";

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
    Console.WriteLine($"Before: {context.GetEndpoint() is not null}");
    await next(context);
});

app.UseRouting();

app.Use(async (context, next) =>
{
    Console.WriteLine($"After: {context.GetEndpoint() is not null}");
    await next(context);
});

app.MapGet("/orders", () => "[]");
// --- end snippet statements ---

await app.StartAsync();
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
    (await client.GetAsync("/orders")).EnsureSuccessStatusCode();
await app.StopAsync();

Console.SetOut(stdout);
var printed = string.Join(", ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL middlewares-006: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS middlewares-006: printed \"{printed}\", only option {marked} matches");
return 0;
