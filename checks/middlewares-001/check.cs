#:sdk Microsoft.NET.Sdk.Web

// Check for middlewares-001 (marked answer: c).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port), sends GET /orders,
// and passes only if exactly one option matches the printed lines and it is the marked one.
// StopAsync waits for the request to finish, so the lines after next are printed before they're read.

var options = new Dictionary<string, string>
{
    ["a"] = "Timing in, Tenant in, Orders, Timing out, Tenant out",
    ["b"] = "Tenant in, Timing in, Orders, Timing out, Tenant out",
    ["c"] = "Timing in, Tenant in, Orders, Tenant out, Timing out",
    ["d"] = "Timing in, Timing out, Tenant in, Tenant out, Orders",
};
const string marked = "c";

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
    Console.WriteLine("Timing in");
    await next(context);
    Console.WriteLine("Timing out");
});

app.Use(async (context, next) =>
{
    Console.WriteLine("Tenant in");
    await next(context);
    Console.WriteLine("Tenant out");
});

app.MapGet("/orders", () =>
{
    Console.WriteLine("Orders");
    return "[]";
});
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
    Console.Error.WriteLine($"FAIL middlewares-001: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS middlewares-001: printed \"{printed}\", only option {marked} matches");
return 0;
