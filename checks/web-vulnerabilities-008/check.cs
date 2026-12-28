#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for web-vulnerabilities-008 (marked answer: c).
// Runs the question's endpoint unchanged on Kestrel (Production, a loopback port) once per option, with IsPartner set
// to that option's body. Sends both partners' URLs and four URLs of other hosts, and reads the host of the Location
// header. An option is right if both partners are accepted and no other host ever is.

using static System.StringComparison;

const string marked = "c";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();
Func<string, Uri, bool> body = null!;

// --- snippet statements ---
string[] partners = ["northpay.example", "parcelbank.example"];

app.MapGet("/signin-complete", (string url) =>
    Uri.TryCreate(url, UriKind.Absolute, out var target)
    && target.Scheme == Uri.UriSchemeHttps
    && IsPartner(url, target)
        ? Results.Redirect(target.AbsoluteUri)
        : Results.Redirect("/"));
// --- end snippet statements ---

var bodies = new Dictionary<string, Func<string, Uri, bool>>
{
    ["a"] = (url, target) => partners.Any(p => target.Host.EndsWith(p, Ordinal)),
    ["b"] = (url, target) => partners.Any(p => url.StartsWith($"https://{p}", Ordinal)),
    ["c"] = (url, target) => partners.Any(p => target.Host.Equals(p, Ordinal)),
    ["d"] = (url, target) => partners.Any(p => url.Contains($"//{p}/", Ordinal)),
};
bool IsPartner(string url, Uri target) => body(url, target);

await app.StartAsync();
using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.First()) };

string[] good = ["https://northpay.example/return?id=17", "https://PARCELBANK.example/done"];
string[] bad =
[
    "https://fakenorthpay.example/",
    "https://northpay.example.evil.test/",
    "https://northpay.example@evil.test/",
    "https://evil.test/?next=//northpay.example/",
];
var options = new Dictionary<string, bool>();
var results = new List<string>();
foreach (var (id, candidate) in bodies)
{
    body = candidate;
    var accepted = 0;
    foreach (var url in good) if (await RedirectHost(url) is "northpay.example" or "parcelbank.example") accepted++;
    var escaped = new List<string>();
    foreach (var url in bad) if (await RedirectHost(url) is { } host) escaped.Add(host);
    options[id] = accepted == good.Length && escaped.Count == 0;
    results.Add($"{id} {accepted} of {good.Length}, other hosts [{string.Join(", ", escaped)}]");
}

await app.StopAsync();
var observed = $"partners accepted per option: {string.Join("; ", results)}";
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL web-vulnerabilities-008: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS web-vulnerabilities-008: {observed}; only option {marked} matches");
return 0;

async Task<string?> RedirectHost(string url)
{
    using var response = await client.GetAsync($"/signin-complete?url={Uri.EscapeDataString(url)}");
    var location = response.Headers.Location!;
    return location.IsAbsoluteUri ? location.Host : null; // "/" stays on the Shop
}
