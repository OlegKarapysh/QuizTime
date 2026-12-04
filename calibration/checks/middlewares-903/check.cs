#:sdk Microsoft.NET.Sdk.Web

// Check for middlewares-903 (marked answer: b).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port), sends GET /orders and
// DELETE /orders/7, and passes only if exactly one option matches which responses carry X-Cache.

const string marked = "b";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

// --- snippet statements ---
app.Use(async (context, next) =>
{
    await next(context);

    if (!context.Response.HasStarted)
        context.Response.Headers["X-Cache"] = "miss";
});

app.MapGet("/orders", () => "[]");
app.MapDelete("/orders/{id:int}", (int id) => Results.NoContent());
// --- end snippet statements ---

await app.StartAsync();
bool getHas, deleteHas;
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
{
    using var get = await client.GetAsync("/orders");
    using var delete = await client.DeleteAsync("/orders/7");
    getHas = get.Headers.Contains("X-Cache");
    deleteHas = delete.Headers.Contains("X-Cache");
}
await app.StopAsync();

var options = new Dictionary<string, (bool Get, bool Delete)>
{
    ["a"] = (true, true),
    ["b"] = (false, true),
    ["c"] = (true, false),
    ["d"] = (false, false),
};
var matching = options.Where(o => o.Value == (getHas, deleteHas)).Select(o => o.Key).ToArray();
var observed = $"GET header {getHas}, DELETE header {deleteHas}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL middlewares-903: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS middlewares-903: {observed}; only option {marked} matches");
return 0;
