#:sdk Microsoft.NET.Sdk.Web
#:package AngleSharp@1.11.0
#:property PublishAot=false

// Check for web-vulnerabilities-003 (marked answer: c).
// Runs the question's endpoint unchanged on Kestrel (Production, a loopback port) and sends each option's returnUrl.
// It reads the raw Location header and resolves it the way a browser does: with AngleSharp's URL parser, which
// implements the WHATWG URL Standard, against https://shop.example.com/signin-complete. The Shop controls a host
// only if it is example.com or ends with .example.com. The check passes only if exactly one option sends the
// browser to a host the Shop doesn't control and it is the marked one.

using AngleSharp.Dom;

var options = new Dictionary<string, string>
{
    ["a"] = "https://example.com@login-help.net/welcome",
    ["b"] = "https://example.com.cdn-edge.net/welcome",
    ["c"] = "https://shopexample.com/account/welcome",
    ["d"] = "https://partners.net/welcome#example.com",
};
const string marked = "c";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

// --- snippet statements ---
app.MapGet("/signin-complete", (string? returnUrl) =>
{
    // Partner apps live on subdomains of example.com
    if (Uri.TryCreate(returnUrl, UriKind.Absolute, out var target)
        && target.Scheme == Uri.UriSchemeHttps
        && target.Host.EndsWith("example.com", StringComparison.OrdinalIgnoreCase))
    {
        return Results.Redirect(target.AbsoluteUri);
    }

    return Results.Redirect("/");
});
// --- end snippet statements ---

await app.StartAsync();
using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.First()) };

var page = new Url("https://shop.example.com/signin-complete");
var offsite = new List<string>();
var observed = new List<string>();
foreach (var (id, value) in options)
{
    using var response = await client.GetAsync("/signin-complete?returnUrl=" + Uri.EscapeDataString(value));
    var location = response.Headers.NonValidated["Location"].ToString();
    var host = new Url(page, location).HostName;
    if (host != "example.com" && !host.EndsWith(".example.com", StringComparison.Ordinal)) offsite.Add(id);
    observed.Add($"{id}: Location {location} -> host {host}");
}
await app.StopAsync();

if (offsite is not [marked])
{
    Console.Error.WriteLine($"FAIL web-vulnerabilities-003: off-site options [{string.Join(", ", offsite)}] ({string.Join("; ", observed)}); expected only {marked}");
    return 1;
}

Console.WriteLine($"PASS web-vulnerabilities-003: only option {marked} leaves the Shop ({string.Join("; ", observed)})");
return 0;
