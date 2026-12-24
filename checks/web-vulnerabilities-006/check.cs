#:sdk Microsoft.NET.Sdk.Web
#:package AngleSharp@1.11.0
#:property PublishAot=false

// Check for web-vulnerabilities-006 (marked answer: d).
// Runs the question's endpoint unchanged on Kestrel (Production, a loopback port) and sends each option's returnUrl.
// It reads the raw Location header and resolves it the way a browser does: with AngleSharp's URL parser, which
// implements the WHATWG URL Standard, against https://shop.example.com/signin-complete. Passes only if exactly the
// marked option's value ends up on a host other than shop.example.com.
// It also asserts what the explanation says: a and c are sent home, b passes the check but stays on the Shop,
// redirecting to the checked Uri's AbsoluteUri keeps every value that passes on the Shop, and LocalRedirect's
// IsLocalUrl rejects a and d.

using AngleSharp.Dom;
using Microsoft.AspNetCore.Http.HttpResults;

const string marked = "d";
var values = new Dictionary<string, string>
{
    ["a"] = "//evil.example/account/sign-in",
    ["b"] = "/orders/..//evil.example/sign-in",
    ["c"] = "https://shop.example.com@evil.example",
    ["d"] = "/\\evil.example/account/sign-in",
};

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

// --- snippet statements ---
var site = new Uri("https://shop.example.com");

app.MapGet("/signin-complete", (string returnUrl) =>
{
    // Only URLs that resolve to our own host; anything else goes home
    if (!Uri.TryCreate(site, returnUrl, out var target) || target.Host != site.Host)
    {
        return Results.Redirect("/");
    }

    return Results.Redirect(returnUrl);
});
// --- end snippet statements ---

await app.StartAsync();
using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.First()) };

var page = new Url("https://shop.example.com/signin-complete");
var offsite = new List<string>();
var observed = new List<string>();
var problems = new List<string>();
foreach (var (id, value) in values)
{
    using var response = await client.GetAsync("/signin-complete?returnUrl=" + Uri.EscapeDataString(value));
    var location = response.Headers.NonValidated["Location"].ToString();
    var resolved = new Url(page, location);
    if (resolved.HostName != "shop.example.com") offsite.Add(id);
    observed.Add($"{id}: Location {location} -> {resolved.Href}");

    var passed = id is "b" or "d";
    if (location != (passed ? value : "/")) problems.Add($"{id} came back as {location}");
    if (passed && new Url(new Uri(site, value).AbsoluteUri).HostName != "shop.example.com") problems.Add($"AbsoluteUri of {id} leaves the site");
    if (id is "a" or "d" && RedirectHttpResult.IsLocalUrl(value)) problems.Add($"IsLocalUrl accepts {id}");
}
await app.StopAsync();

if (offsite is not [marked] || problems.Count > 0)
{
    Console.Error.WriteLine($"FAIL web-vulnerabilities-006: off-site [{string.Join(", ", offsite)}] ({string.Join("; ", observed)}); problems [{string.Join("; ", problems)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS web-vulnerabilities-006: only option {marked} leaves the site ({string.Join("; ", observed)})");
return 0;
