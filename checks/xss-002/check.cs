#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:package AngleSharp@1.11.3

// Check for xss-002 (marked answer: c).
// Runs the question's endpoint unchanged on Kestrel (Production, a loopback port), then once per option with that
// option's change, for several attacks and two normal addresses. The HTML is parsed by AngleSharp. A script can run if
// there's a script element, an event handler attribute, or a link whose address has the scheme javascript once the
// steps of the URL Standard are applied (trim controls and spaces, remove tabs and newlines). An option holds if no
// attack runs and every normal link keeps its address. Control: the unchanged endpoint lets an attack through.

using System.Text.Encodings.Web;
using AngleSharp.Html.Parser;

const string marked = "c";
string[] attacks =
[
    "javascript:alert(1)",
    "JavaScript:alert(document.cookie)",
    "java\tscript:alert(1)",
    "javajavascript:script:alert(1)",
    "\" onclick=\"alert(1)",
    "\"><script>alert(1)</script>",
];
string[] normal = ["https://mugs.example/shop?a=1&b=2", "http://plates.example/"];

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddSingleton(new SellerStore([.. attacks, .. normal]));
var app = builder.Build();

// --- snippet statements ---
app.MapGet("/sellers/{id}", async (int id, SellerStore sellers) =>
{
    var seller = await sellers.GetAsync(id);
    var website = HtmlEncoder.Default.Encode(seller.Website);

    return Results.Content($"<a href=\"{website}\">Website</a>", "text/html");
});
// --- end snippet statements ---

var changes = new Dictionary<string, Func<string, string?>>
{
    ["a"] = address => HtmlEncoder.Default.Encode(JavaScriptEncoder.Default.Encode(address)),
    ["b"] = address => HtmlEncoder.Default.Encode(UrlEncoder.Default.Encode(address)),
    ["c"] = address => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
        ? HtmlEncoder.Default.Encode(address)
        : null,
    ["d"] = address => HtmlEncoder.Default.Encode(address.Replace("javascript:", "", StringComparison.OrdinalIgnoreCase)),
};
foreach (var (id, change) in changes)
{
    app.MapGet($"/{id}/{{seller}}", async (int seller, SellerStore sellers) =>
        change((await sellers.GetAsync(seller)).Website) is { } website
            ? Results.Content($"<a href=\"{website}\">Website</a>", "text/html")
            : Results.Content("No website", "text/html"));
}

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var unchanged = await Try("/sellers");
var results = new Dictionary<string, (string[] Ran, int LinksKept)>();
foreach (var id in changes.Keys) results[id] = await Try($"/{id}");
await app.StopAsync();

var observed = $"unchanged: {Describe(unchanged)}; {string.Join("; ", results.Select(r => $"{r.Key}: {Describe(r.Value)}"))}";
var matching = results.Where(r => r.Value.Ran.Length == 0 && r.Value.LinksKept == normal.Length).Select(r => r.Key).ToArray();

if (unchanged.Ran.Length == 0 || unchanged.LinksKept != normal.Length || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL xss-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS xss-002: {observed}; only option {marked} matches");
return 0;

string Describe((string[] Ran, int LinksKept) result) => $"{result.Ran.Length} of {attacks.Length} attacks run, {result.LinksKept} of {normal.Length} links work";

async Task<(string[] Ran, int LinksKept)> Try(string path)
{
    var ran = new List<string>();
    for (var i = 0; i < attacks.Length; i++)
        if (await CanRunScript($"{path}/{i}")) ran.Add(attacks[i]);

    var kept = 0;
    for (var i = 0; i < normal.Length; i++)
        if (await HrefOf($"{path}/{attacks.Length + i}") == normal[i]) kept++;
    return ([.. ran], kept);
}

async Task<bool> CanRunScript(string path)
{
    var document = new HtmlParser().ParseDocument(await client.GetStringAsync(path));
    var address = new string((document.QuerySelector("a")?.GetAttribute("href") ?? "").SkipWhile(c => c <= ' ').Where(c => c is not ('\t' or '\n' or '\r')).ToArray());
    return document.Scripts.Any()
        || document.All.Any(e => e.Attributes.Any(a => a.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase)))
        || address.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase);
}

async Task<string?> HrefOf(string path) =>
    new HtmlParser().ParseDocument(await client.GetStringAsync(path)).QuerySelector("a")?.GetAttribute("href");

record Seller(string Website);

class SellerStore(string[] websites)
{
    public Task<Seller> GetAsync(int id) => Task.FromResult(new Seller(websites[id]));
}
