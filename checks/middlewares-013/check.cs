#:sdk Microsoft.NET.Sdk.Web

// Check for middlewares-013 (marked answer: b).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port, ProblemDetails registered
// as the stem says). ResolveTenantAsync, the "not shown" helper, throws as if the tenant database were down.
// Sends GET /orders and captures what the Console.WriteLine call prints. As a sanity check the client must
// get the handler's 500 ProblemDetails, so the exception really reached UseExceptionHandler.
// StopAsync waits for the request to finish, so every line is printed before it's read.
// Passes only if exactly one option matches the printed lines and it is the marked one.

var options = new Dictionary<string, string>
{
    ["a"] = "Request log: 500",
    ["b"] = "Request log: 200",
    ["c"] = "",
    ["d"] = "Request log: 200, Request log: 500",
};
const string marked = "b";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddProblemDetails();
var app = builder.Build();

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
app.UseExceptionHandler();

app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    finally
    {
        Console.WriteLine($"Request log: {context.Response.StatusCode}");
    }
});

app.Use(async (context, next) =>
{
    context.Items["Tenant"] = await ResolveTenantAsync(context);
    await next(context);
});

app.MapGet("/orders", () => "[]");
// --- end snippet statements ---

await app.StartAsync();
int status;
string? contentType;
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
using (var response = await client.GetAsync("/orders"))
{
    status = (int)response.StatusCode;
    contentType = response.Content.Headers.ContentType?.MediaType;
}
await app.StopAsync();

Console.SetOut(stdout);
var printed = string.Join(", ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();
var observed = $"printed \"{printed}\"; client got {status} {contentType}";

if (matching is not [marked] || status != 500 || contentType != "application/problem+json")
{
    Console.Error.WriteLine($"FAIL middlewares-013: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}, client must get a 500 ProblemDetails");
    return 1;
}

Console.WriteLine($"PASS middlewares-013: {observed}; only option {marked} matches");
return 0;

static async Task<string> ResolveTenantAsync(HttpContext context)
{
    await Task.Yield();
    throw new TimeoutException("Tenant database is unavailable.");
}
