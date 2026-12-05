#:sdk Microsoft.NET.Sdk.Web

// Check for middlewares-005 (marked answer: d).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port, no UseRouting call),
// sends GET /orders/42 then GET /orders/abc, and passes only if exactly one option matches the printed
// lines and it is the marked one.

var options = new Dictionary<string, string>
{
    ["a"] = "no match, then no match",
    ["b"] = "matched, then matched",
    ["c"] = "no match, then matched",
    ["d"] = "matched, then no match",
};
const string marked = "d";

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
    Console.WriteLine(context.GetEndpoint() is null ? "no match" : "matched");
    await next(context);
});

app.MapGet("/orders/{id:int}", (int id) => $"Order {id}");
// --- end snippet statements ---

await app.StartAsync();
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
{
    await client.GetAsync("/orders/42");
    await client.GetAsync("/orders/abc");
}
await app.StopAsync();

Console.SetOut(stdout);
var printed = string.Join(", then ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL middlewares-005: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS middlewares-005: printed \"{printed}\", only option {marked} matches");
return 0;
