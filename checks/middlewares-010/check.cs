#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for middlewares-010 (marked answer: b).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port) and sends GET /orders/7.
// PublishAot is off so System.Text.Json can serialize Order by reflection, as in a regular web project.
// An outer middleware, added before the snippet, records the exception that leaves it; the client reads
// the response headers. Each option is an outcome:
//   a: no exception, and the response carries X-Api-Version;
//   b: the OnStarting call throws InvalidOperationException ("OnStarting cannot be set ..."), no header;
//   c: no exception and no header;
//   d: the header assignment throws ("Headers are read-only ...").
// Passes only if exactly one option matches what was observed and it is the marked one.

const string marked = "b";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

Exception? thrown = null;
app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    catch (Exception e)
    {
        thrown = e;
        throw;
    }
});

// --- snippet statements ---
app.Use(async (context, next) =>
{
    await next(context);

    context.Response.OnStarting(() =>
    {
        context.Response.Headers["X-Api-Version"] = "2";
        return Task.CompletedTask;
    });
});

app.MapGet("/orders/{id:int}", (int id) => Results.Ok(new Order(id, "Paid")));
// --- end snippet statements ---

await app.StartAsync();
int status;
bool hasHeader;
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
using (var response = await client.GetAsync("/orders/7", HttpCompletionOption.ResponseHeadersRead))
{
    status = (int)response.StatusCode;
    hasHeader = response.Headers.Contains("X-Api-Version");
}
await app.StopAsync();

var onStartingThrew = thrown is InvalidOperationException && thrown.Message.StartsWith("OnStarting cannot be set");
var headerThrew = thrown is InvalidOperationException && thrown.Message.StartsWith("Headers are read-only");
var options = new Dictionary<string, bool>
{
    ["a"] = thrown is null && hasHeader,
    ["b"] = onStartingThrew && !hasHeader,
    ["c"] = thrown is null && !hasHeader,
    ["d"] = headerThrew,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();
var observed = $"status {status}, header {hasHeader}, thrown {thrown?.GetType().Name ?? "nothing"}: \"{thrown?.Message}\"";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL middlewares-010: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS middlewares-010: {observed}; only option {marked} matches");
return 0;

// --- snippet types ---
record Order(int Id, string Status);
