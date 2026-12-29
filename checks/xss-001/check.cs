#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:package AngleSharp@1.11.3

// Check for xss-001 (marked answer: b and e).
// Runs the question's five endpoints unchanged on Kestrel (Production, a loopback port) and opens each with the script
// as q. The script runs if the browser parses the response as HTML (the content type is text/html) and that HTML,
// parsed by AngleSharp as a browser does, has a script element with the attacker's code. Exactly the marked options
// must do so. The response must carry no Content-Security-Policy, which could block the script.

using System.Text.Encodings.Web;
using AngleSharp.Html.Parser;

string[] marked = ["b", "e"];
var paths = new Dictionary<string, string>
{
    ["a"] = "/search/1",
    ["b"] = "/search/2",
    ["c"] = "/search/3",
    ["d"] = "/search/4",
    ["e"] = "/search/5",
};

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

// --- snippet statements ---
app.MapGet("/search/1", (string q) => $"<p>Nothing found for {q}</p>");

app.MapGet("/search/2", (string q) =>
    Results.Content($"<p>Nothing found for {q}</p>", "text/html"));

app.MapGet("/search/3", (string q) =>
    new { message = $"<p>Nothing found for {q}</p>" });

app.MapGet("/search/4", (string q) => Results.Content(
    $"<p>Nothing found for {HtmlEncoder.Default.Encode(q)}</p>", "text/html"));

app.MapGet("/search/5", async (string q, HttpResponse response) =>
{
    response.ContentType = "text/html";
    await response.WriteAsync($"<p>Nothing found for {q}</p>");
});
// --- end snippet statements ---

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

var seen = new List<string>();
var matching = new List<string>();
foreach (var (id, path) in paths)
{
    using var response = await client.GetAsync($"{path}?q={Uri.EscapeDataString("<script>alert(1)</script>")}");
    response.EnsureSuccessStatusCode();
    var type = response.Content.Headers.ContentType?.MediaType;
    var scripts = new HtmlParser().ParseDocument(await response.Content.ReadAsStringAsync()).Scripts;
    var runs = type == "text/html" && scripts.Any(s => s.TextContent == "alert(1)") && !response.Headers.Contains("Content-Security-Policy");
    seen.Add($"{path} {type} {(runs ? "runs" : "doesn't run")}");
    if (runs) matching.Add(id);
}
await app.StopAsync();

var observed = string.Join("; ", seen);
if (!matching.SequenceEqual(marked))
{
    Console.Error.WriteLine($"FAIL xss-001: {observed}; matching options [{string.Join(", ", matching)}]; marked [{string.Join(", ", marked)}]");
    return 1;
}

Console.WriteLine($"PASS xss-001: {observed}; only options {string.Join(" and ", marked)} match");
return 0;
