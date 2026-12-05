#:sdk Microsoft.NET.Sdk.Web

// Check for middlewares-007 (marked answer: b).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port) and sends GET /orders
// and DELETE /orders/7. A response "has the header" only if it arrives complete with X-Elapsed-Ms.
// An outer middleware, added before the snippet, records the exception the GET throws, so the check
// also proves why the GET loses the header. Passes only if exactly one option matches.

const string marked = "b";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

var thrown = new Dictionary<string, string>();
app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    catch (Exception e)
    {
        lock (thrown) thrown[context.Request.Method] = e.GetType().Name;
        throw;
    }
});

// --- snippet statements ---
app.Use(async (context, next) =>
{
    var started = TimeProvider.System.GetTimestamp();
    await next(context);
    var elapsed = TimeProvider.System.GetElapsedTime(started);
    context.Response.Headers["X-Elapsed-Ms"] = $"{elapsed.TotalMilliseconds:F0}";
});

app.MapGet("/orders", () => "[]");
app.MapDelete("/orders/{id:int}", (int id) => Results.NoContent());
// --- end snippet statements ---

await app.StartAsync();
bool getHas, deleteHas;
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
{
    getHas = await HasHeader(client, HttpMethod.Get, "/orders");
    deleteHas = await HasHeader(client, HttpMethod.Delete, "/orders/7");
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
var observed = $"GET header {getHas}, DELETE header {deleteHas}, GET threw {thrown.GetValueOrDefault("GET", "nothing")}";

if (matching is not [marked] || thrown.GetValueOrDefault("GET") != nameof(InvalidOperationException))
{
    Console.Error.WriteLine($"FAIL middlewares-007: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}, GET must throw InvalidOperationException");
    return 1;
}

Console.WriteLine($"PASS middlewares-007: {observed}; only option {marked} matches");
return 0;

static async Task<bool> HasHeader(HttpClient client, HttpMethod method, string path)
{
    try
    {
        using var response = await client.SendAsync(new HttpRequestMessage(method, path));
        await response.Content.ReadAsStringAsync();
        return response.Headers.Contains("X-Elapsed-Ms");
    }
    catch (HttpRequestException)
    {
        return false;
    }
}
