#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for middlewares-015 (marked answer: b).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port) and POSTs
// {"id":"evt_1","amount":12.50} as application/json to /webhooks/payments. PublishAot is off so
// System.Text.Json can bind PaymentEvent by reflection, as in a regular web project. IsValidSignature
// (the "not shown" helper) returns true only when it receives the whole JSON, so a 401 would mean the
// middleware didn't read the body. An outer middleware, added before the snippet, records any exception.
// Each option is an outcome:
//   a: 200 with the event id in the body;
//   b: 400, no exception (binding failed before the handler ran);
//   c: 200 without the event id (the handler got a default event);
//   d: an ObjectDisposedException from reading a closed body.
// Passes only if the signature check saw the JSON and exactly one option matches, the marked one.

using System.Text;

const string marked = "b";
const string json = """{"id":"evt_1","amount":12.50}""";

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

string? seenPayload = null;

// --- snippet statements ---
app.Use(async (context, next) =>
{
    context.Request.EnableBuffering();

    using var reader = new StreamReader(context.Request.Body, leaveOpen: true);
    var payload = await reader.ReadToEndAsync();

    if (!IsValidSignature(payload, context.Request.Headers["X-Signature"]))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return;
    }

    await next(context);
});

app.MapPost("/webhooks/payments", (PaymentEvent evt) => Results.Ok(evt.Id));
// --- end snippet statements ---

await app.StartAsync();
int status;
string body;
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
{
    using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/payments")
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
        Headers = { { "X-Signature", "sha256=valid" } },
    };
    using var response = await client.SendAsync(request);
    status = (int)response.StatusCode;
    body = await response.Content.ReadAsStringAsync();
}
await app.StopAsync();

var options = new Dictionary<string, bool>
{
    ["a"] = status == 200 && body.Contains("evt_1"),
    ["b"] = status == 400 && thrown is null,
    ["c"] = status == 200 && !body.Contains("evt_1"),
    ["d"] = thrown is ObjectDisposedException,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();
var observed = $"status {status}, body \"{body}\", thrown {thrown?.GetType().Name ?? "nothing"}, signature saw \"{seenPayload}\"";

if (seenPayload != json || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL middlewares-015: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}, the signature check must see the JSON");
    return 1;
}

Console.WriteLine($"PASS middlewares-015: {observed}; only option {marked} matches");
return 0;

bool IsValidSignature(string payload, string? signature)
{
    seenPayload = payload;
    return payload == json && signature == "sha256=valid";
}

// --- snippet types ---
record PaymentEvent(string Id, decimal Amount);
