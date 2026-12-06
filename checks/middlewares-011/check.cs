#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for middlewares-011 (marked answer: b).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port) and POSTs
// {"sku":"BOOK-1","quantity":2} as application/json to /orders. PublishAot is off so System.Text.Json can
// bind CreateOrder by reflection, as in a regular web project. An outer middleware, added before the
// snippet, records any exception, and the console is captured to confirm the audit line saw the JSON.
// Each option is an outcome:
//   a: 201, the handler got the order;
//   b: 400, no exception (binding failed before the handler ran);
//   c: the handler ran with a null order, so order.Sku throws NullReferenceException;
//   d: reading the disposed body throws ObjectDisposedException.
// Passes only if the audit line printed the JSON and exactly one option matches, the marked one.

using System.Text;

const string marked = "b";
const string json = """{"sku":"BOOK-1","quantity":2}""";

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

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
app.Use(async (context, next) =>
{
    if (HttpMethods.IsPost(context.Request.Method))
    {
        using var reader = new StreamReader(context.Request.Body);
        var body = await reader.ReadToEndAsync();
        Console.WriteLine($"Audit {context.Request.Path}: {body}");
    }

    await next(context);
});

app.MapPost("/orders", (CreateOrder order) =>
    Results.Created($"/orders/{order.Sku}", order));
// --- end snippet statements ---

await app.StartAsync();
int status;
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
using (var response = await client.PostAsync("/orders", new StringContent(json, Encoding.UTF8, "application/json")))
    status = (int)response.StatusCode;
await app.StopAsync();

Console.SetOut(stdout);
var printed = captured.ToString().Trim();
var auditSawBody = printed == $"Audit /orders: {json}";
var options = new Dictionary<string, bool>
{
    ["a"] = status == 201 && thrown is null,
    ["b"] = status == 400 && thrown is null,
    ["c"] = thrown is NullReferenceException,
    ["d"] = thrown is ObjectDisposedException,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();
var observed = $"status {status}, thrown {thrown?.GetType().Name ?? "nothing"}, printed \"{printed}\"";

if (!auditSawBody || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL middlewares-011: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}, audit must print the JSON");
    return 1;
}

Console.WriteLine($"PASS middlewares-011: {observed}; only option {marked} matches");
return 0;

// --- snippet types ---
record CreateOrder(string Sku, int Quantity);
