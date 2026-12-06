#:sdk Microsoft.NET.Sdk.Web
#:package AngleSharp@1.11.0
#:property PublishAot=false

// Check for web-vulnerabilities-002 (marked answer: b).
// Runs the question's endpoint unchanged on Kestrel (Production, a loopback port) and sends each listed returnUrl.
// For each one it reads the raw Location header and resolves it the way a browser does: with AngleSharp's URL
// parser, which implements the WHATWG URL Standard, against https://shop.example.com/signin-complete. A value
// leaves the site when the resolved host isn't shop.example.com. Each option names a set of values; the check passes
// only if exactly the marked option names the observed set.
// It also asserts what the explanation says: every value comes back unchanged in Location, System.Uri resolves
// value 3 to a path on shop.example.com, and RedirectHttpResult.IsLocalUrl rejects 2 and 3 but accepts 1 and 4.

using AngleSharp.Dom;
using Microsoft.AspNetCore.Http.HttpResults;

var options = new Dictionary<string, string>
{
    ["a"] = "2",
    ["b"] = "2, 3",
    ["c"] = "2, 3, 4",
    ["d"] = "3",
};
const string marked = "b";

var values = new Dictionary<string, string>
{
    ["1"] = "/orders/7?tab=items",
    ["2"] = "//evil.example/login",
    ["3"] = "/\\evil.example/login",
    ["4"] = "/%2F%2Fevil.example/login",
};

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

// --- snippet statements ---
app.MapGet("/signin-complete", (string? returnUrl) =>
{
    // Only paths on this site; anything else goes to the home page
    if (string.IsNullOrEmpty(returnUrl) || !returnUrl.StartsWith('/'))
    {
        return Results.Redirect("/");
    }

    return Results.Redirect(returnUrl);
});
// --- end snippet statements ---

await app.StartAsync();
using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.First()) };

const string page = "https://shop.example.com/signin-complete";
var offsite = new List<string>();
var observed = new List<string>();
var problems = new List<string>();
foreach (var (label, value) in values)
{
    using var response = await client.GetAsync("/signin-complete?returnUrl=" + Uri.EscapeDataString(value));
    var location = response.Headers.NonValidated["Location"].ToString();
    var resolved = new Url(new Url(page), location);
    if (resolved.HostName != "shop.example.com") offsite.Add(label);
    observed.Add($"{label}: Location {location} -> {resolved.Href}");

    if (location != value) problems.Add($"value {label} came back as {location}");
    if (RedirectHttpResult.IsLocalUrl(value) != (label is "1" or "4")) problems.Add($"IsLocalUrl({value}) is {RedirectHttpResult.IsLocalUrl(value)}");
}
await app.StopAsync();

var dotnetHost = new Uri(new Uri(page), values["3"]).Host;
if (dotnetHost != "shop.example.com") problems.Add($"System.Uri resolved value 3 to host {dotnetHost}");

var observedSet = string.Join(", ", offsite);
var matching = options.Where(o => o.Value == observedSet).Select(o => o.Key).ToArray();
if (problems.Count > 0 || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL web-vulnerabilities-002: off-site [{observedSet}] ({string.Join("; ", observed)}); problems [{string.Join("; ", problems)}]; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS web-vulnerabilities-002: off-site [{observedSet}] ({string.Join("; ", observed)}), only option {marked} matches");
return 0;
