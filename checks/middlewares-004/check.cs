#:sdk Microsoft.NET.Sdk.Web

// Check for middlewares-004 (marked answer: a, c, e).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port) and sends GET /
// without X-Api-Key. Each option is evaluated against the observed body and printed lines; the check
// passes only if the set of true options is exactly the marked set.

string[] marked = ["a", "c", "e"];

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
app.Use(async (context, next) =>
{
    Console.WriteLine("Timing start");
    await next(context);
    Console.WriteLine($"Timing {context.Response.StatusCode}");
});

app.Use(async (context, next) =>
{
    if (!context.Request.Headers.ContainsKey("X-Api-Key"))
    {
        context.Response.StatusCode = 401;
        return;
    }

    await next(context);
});

app.Run(context => context.Response.WriteAsync("Orders"));

app.Use(async (context, next) =>
{
    Console.WriteLine("Audit");
    await next(context);
});
// --- end snippet statements ---

await app.StartAsync();
HttpResponseMessage response;
string body;
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
{
    response = await client.GetAsync("/");
    body = await response.Content.ReadAsStringAsync();
}
await app.StopAsync();

Console.SetOut(stdout);
var lines = captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
var options = new Dictionary<string, bool>
{
    ["a"] = lines.Contains("Timing 401"),
    ["b"] = lines.Count(line => line == "Audit") == 1,
    ["c"] = body.Length == 0,
    ["d"] = body == "Orders",
    ["e"] = lines.Contains("Timing start"),
};
var correct = options.Where(o => o.Value).Select(o => o.Key).ToArray();
var observed = $"status {(int)response.StatusCode}, body \"{body}\", printed [{string.Join(" | ", lines)}]";

if (!correct.SequenceEqual(marked))
{
    Console.Error.WriteLine($"FAIL middlewares-004: {observed}; true options [{string.Join(", ", correct)}]; marked [{string.Join(", ", marked)}]");
    return 1;
}

Console.WriteLine($"PASS middlewares-004: {observed}; true options are exactly [{string.Join(", ", marked)}]");
return 0;
