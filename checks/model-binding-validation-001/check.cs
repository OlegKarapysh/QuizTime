#:sdk Microsoft.NET.Sdk.Web
#:property Nullable=enable
#:property PublishAot=false

// Check for model-binding-validation-001 (marked answer: b).
// Runs the question's controller unchanged on Kestrel (Production, a loopback port) in a nullable-enabled build.
// PublishAot=false gives the reflection-based MVC of a normal project; file-based apps default to AOT, which MVC
// doesn't support. It posts { "customerId": "c-17" } to /orders and passes only if exactly one option matches the
// status and body and it is the marked one. Control: the same post with a comment must return 200.

using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddControllers();
var app = builder.Build();
app.MapControllers();

await app.StartAsync();
int status, controlStatus;
string body;
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
{
    using (var response = await client.PostAsync("/orders", Json("""{ "customerId": "c-17" }""")))
        (status, body) = ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    using (var response = await client.PostAsync("/orders", Json("""{ "customerId": "c-17", "comment": "ring twice" }""")))
        controlStatus = (int)response.StatusCode;
}
await app.StopAsync();

if (controlStatus != 200)
{
    Console.Error.WriteLine($"FAIL model-binding-validation-001: control post with a comment returned {controlStatus}; expected 200");
    return 1;
}

using var json = JsonDocument.Parse(body);
var errors = json.RootElement.TryGetProperty("errors", out var e) ? e.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(m => m.GetString()).ToArray()) : [];
string? comment = status == 200 && json.RootElement.TryGetProperty("comment", out var c) ? c.GetString() : "(absent)";

var options = new Dictionary<string, bool>
{
    ["a"] = status == 200 && comment is null,
    ["b"] = status == 400 && errors.Count == 1 && errors.TryGetValue("Comment", out var m) && m is ["The Comment field is required."],
    ["c"] = status == 400 && errors.Keys.Any(k => k.StartsWith('$') || k == "request"),
    ["d"] = status == 200 && comment == "",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();
const string marked = "b";
if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL model-binding-validation-001: returned {status} {body}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS model-binding-validation-001: returned {status} with errors {JsonSerializer.Serialize(errors)}; control with a comment returned 200; only option {marked} matches");
return 0;

static StringContent Json(string text) => new(text, System.Text.Encoding.UTF8, "application/json");

// --- snippet types ---
[ApiController]
[Route("orders")]
public class OrdersController : ControllerBase
{
    [HttpPost]
    public IActionResult Create(CreateOrderRequest request) => Ok(request);
}

public record CreateOrderRequest(string CustomerId, string Comment);
