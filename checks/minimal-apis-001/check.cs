#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for minimal-apis-001 (marked answer: b).
// Runs the question's endpoint unchanged on Kestrel (Production, a loopback port), sends GET /orders?page=abc and
// passes only if exactly one option matches the status, body and whether the handler printed, and it is the marked
// one. PublishAot=false gives the runtime binding of a normal project; file-based apps default to AOT and the
// source-generated binder. Control: GET /orders must run the handler and return 200 "Page 1".

var options = new Dictionary<string, Func<int, string, bool, bool>>
{
    ["a"] = (status, body, ran) => status == 200 && body == "Page 1" && ran,
    ["b"] = (status, body, ran) => status == 400 && !ran,
    ["c"] = (status, body, ran) => status == 404 && !ran,
    ["d"] = (status, body, ran) => status == 500,
};
const string marked = "b";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
app.MapGet("/orders", (int? page) =>
{
    var current = page ?? 1;
    Console.WriteLine($"Listing page {current}");
    return $"Page {current}";
});
// --- end snippet statements ---

int status, controlStatus;
string body, controlBody, printed, controlPrinted;
await app.StartAsync();
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
{
    using (var response = await client.GetAsync("/orders?page=abc"))
        (status, body) = ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    printed = captured.ToString().Trim();

    using (var response = await client.GetAsync("/orders"))
        (controlStatus, controlBody) = ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    controlPrinted = captured.ToString().Trim()[printed.Length..].Trim();
}
await app.StopAsync();
Console.SetOut(stdout);

if (controlStatus != 200 || controlBody != "Page 1" || controlPrinted != "Listing page 1")
{
    Console.Error.WriteLine($"FAIL minimal-apis-001: control GET /orders returned {controlStatus} \"{controlBody}\" and printed \"{controlPrinted}\"; expected 200 \"Page 1\" and \"Listing page 1\"");
    return 1;
}

var ran = printed.Length > 0;
var matching = options.Where(o => o.Value(status, body, ran)).Select(o => o.Key).ToArray();
if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL minimal-apis-001: GET /orders?page=abc returned {status} \"{body}\", handler printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS minimal-apis-001: GET /orders?page=abc returned {status} and the handler didn't run; control GET /orders returned 200 \"Page 1\"; only option {marked} matches");
return 0;
