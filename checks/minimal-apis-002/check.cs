#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for minimal-apis-002 (marked answer: c).
// Runs the question's endpoint on Kestrel in Production and sends the three requests. As a control, a correct request
// with a real date must return 200.

using System.Text;

const string marked = "c";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
await using var app = builder.Build();

// --- snippet statements ---
app.MapPost("/orders/{id:int}/ship",
    (int id, DateOnly? date, ShipRequest request) =>
        $"Order {id}: {request.Carrier}, {date}");
// --- end snippet statements ---

await app.StartAsync();
using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var codes = string.Join(", ",
    await PostAsync("/orders/7/ship?date=tomorrow", "application/json"),
    await PostAsync("/orders/seven/ship", "application/json"),
    await PostAsync("/orders/7/ship", "text/plain"));
var control = await PostAsync("/orders/7/ship?date=2026-12-24", "application/json");
await app.StopAsync();

var observed = $"{codes}; a correct request {control}";
var options = new Dictionary<string, bool>
{
    ["a"] = control == 200 && codes == "200, 404, 415",
    ["b"] = control == 200 && codes == "400, 400, 400",
    ["c"] = control == 200 && codes == "400, 404, 415",
    ["d"] = control == 200 && codes == "400, 400, 415",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL minimal-apis-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS minimal-apis-002: {observed}; only option {marked} matches");
return 0;

async Task<int> PostAsync(string url, string contentType)
{
    using var body = new StringContent("{\"carrier\":\"Post\"}", Encoding.UTF8, contentType);
    using var response = await http.PostAsync(url, body);
    return (int)response.StatusCode;
}

// --- snippet types ---
record ShipRequest(string Carrier);
