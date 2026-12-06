#:sdk Microsoft.NET.Sdk.Web

// Check for routing-001 (marked answer: b).
// Maps the question's endpoints unchanged on Kestrel (Production, a loopback port), sends GET /orders/latest
// and passes only if exactly one option matches the status and body and it is the marked one.
// Controls: GET /orders/42 and GET /orders/a/b must reach {id} and the catch-all, so the other endpoints work.

var options = new Dictionary<string, Func<int, string, bool>>
{
    ["a"] = (status, body) => status == 200 && body == "order latest",
    ["b"] = (status, body) => status == 200 && body == "latest order",
    ["c"] = (status, body) => status == 200 && body == "fallback latest",
    ["d"] = (status, body) => status == 500,
};
const string marked = "b";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

// --- snippet statements ---
app.MapGet("/orders/{id}", (string id) => $"order {id}");
app.MapGet("/orders/latest", () => "latest order");
app.MapGet("/orders/{**path}", (string path) => $"fallback {path}");
// --- end snippet statements ---

await app.StartAsync();
var results = new Dictionary<string, (int Status, string Body)>();
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
{
    foreach (var path in new[] { "/orders/latest", "/orders/42", "/orders/a/b" })
    {
        using var response = await client.GetAsync(path);
        results[path] = ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }
}
await app.StopAsync();

var (status, body) = results["/orders/latest"];
var observed = $"{status} \"{body}\"";
if (results["/orders/42"] != (200, "order 42") || results["/orders/a/b"] != (200, "fallback a/b"))
{
    Console.Error.WriteLine($"FAIL routing-001: controls returned {results["/orders/42"]} and {results["/orders/a/b"]}; expected (200, order 42) and (200, fallback a/b)");
    return 1;
}

var matching = options.Where(o => o.Value(status, body)).Select(o => o.Key).ToArray();
if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL routing-001: GET /orders/latest returned {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS routing-001: GET /orders/latest returned {observed}, controls reached {{id}} and the catch-all; only option {marked} matches");
return 0;
