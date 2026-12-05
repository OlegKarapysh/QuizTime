#:sdk Microsoft.NET.Sdk.Web

// Check for middlewares-002 (marked answer: b).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port, ProblemDetails
// registered as the stem says) and sends GET /invoices/7 without X-Tenant. Option b holds only if the
// response is a 500 with an empty body. As a control, a request with X-Tenant to a throwing endpoint
// must get the handler's ProblemDetails, so the handler is shown to work for what follows it.

const string marked = "b";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddProblemDetails();
var app = builder.Build();

// --- snippet statements ---
app.Use(async (context, next) =>
{
    if (!context.Request.Headers.ContainsKey("X-Tenant"))
        throw new InvalidOperationException("No tenant.");

    await next(context);
});

app.UseExceptionHandler();

app.MapGet("/invoices/{id:int}", (int id) => $"Invoice {id}");
// --- end snippet statements ---

app.MapGet("/control", string () => throw new InvalidOperationException("Control."));

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var response = await client.GetAsync("/invoices/7");
var body = await response.Content.ReadAsStringAsync();

using var control = new HttpRequestMessage(HttpMethod.Get, "/control") { Headers = { { "X-Tenant", "shop" } } };
var controlResponse = await client.SendAsync(control);
var controlType = controlResponse.Content.Headers.ContentType?.MediaType;
await app.StopAsync();

var observed = $"status {(int)response.StatusCode}, body \"{body}\"; control: status {(int)controlResponse.StatusCode}, {controlType}";
var holds = (int)response.StatusCode == 500 && body.Length == 0 && (int)controlResponse.StatusCode == 500 && controlType == "application/problem+json";

if (!holds || marked != "b")
{
    Console.Error.WriteLine($"FAIL middlewares-002: {observed}; expected an empty 500 and a ProblemDetails control (option b), marked {marked}");
    return 1;
}

Console.WriteLine($"PASS middlewares-002: {observed}; only option b matches");
return 0;
