#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for http-003 (marked answer: b).
// Runs the question's endpoints unchanged on Kestrel (Production, a loopback port) and posts an order to the old address
// with a default HttpClient. A middleware records each request, so an option matches on the final status and on what the
// client sent to the new address. As a control, a redirect that preserves the method must end in a 200.

using System.Net.Http.Json;

const string marked = "b";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
await using var app = builder.Build();

var requests = new List<string>();
app.Use(async (context, next) =>
{
    context.Request.EnableBuffering();
    var body = await new StreamReader(context.Request.Body, leaveOpen: true).ReadToEndAsync();
    context.Request.Body.Position = 0;
    requests.Add($"{context.Request.Method} {context.Request.Path} {body}".TrimEnd());
    await next(context);
});

// --- snippet statements ---
app.MapPost("/orders", () => Results.Redirect("/v2/orders"));

app.MapPost("/v2/orders", (Order order) => Results.Ok(order));
// --- end snippet statements ---

app.MapPost("/control/307", () => Results.Redirect("/v2/orders", preserveMethod: true));
app.MapPost("/control/308", () => Results.Redirect("/v2/orders", permanent: true, preserveMethod: true));

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var question = await PostAsync("/orders");
var temporary = await PostAsync("/control/307");
var permanent = await PostAsync("/control/308");
await app.StopAsync();

const string repeated = "POST /v2/orders {\"product\":\"Tea\"}";
var controls = temporary == $"200 after {repeated}" && permanent == temporary;
var observed = $"302 [{question}], 307 [{temporary}], 308 [{permanent}]";
var options = new Dictionary<string, bool>
{
    ["a"] = question == $"200 after {repeated}",
    ["b"] = question == "405 after GET /v2/orders",
    ["c"] = question.StartsWith("302 after POST /orders"),
    ["d"] = question == "400 after POST /v2/orders",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL http-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS http-003: {observed}; only option {marked} matches");
return 0;

async Task<string> PostAsync(string path)
{
    requests.Clear();
    using var response = await client.PostAsJsonAsync(path, new Order("Tea"));
    return $"{(int)response.StatusCode} after {requests[^1]}";
}

record Order(string Product);
