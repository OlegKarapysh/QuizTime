#:sdk Microsoft.NET.Sdk.Web

// Check for input-sanitization-002 (marked answer: a).
// Runs the question's endpoint unchanged on Kestrel (Production, a loopback port). Temporary folders stand in for
// /srv/shop (with invoices as root, invoices-old beside it and keys.pdf above it) and for /etc. An option matches if
// its request returns a file from outside root; option d matches if none does. As a control, the same endpoint with a
// separator at the end of root must refuse the sibling folder and still serve an invoice.

const string marked = "a";

var shop = Directory.CreateTempSubdirectory("shop-").FullName;
var etc = Directory.CreateTempSubdirectory("etc-").FullName;
var root = Path.Combine(shop, "invoices");
Directory.CreateDirectory(root);
Directory.CreateDirectory(root + "-old");
File.WriteAllText(Path.Combine(root, "1.pdf"), "invoice");
File.WriteAllText(Path.Combine(root + "-old", "1.pdf"), "old invoice");
File.WriteAllText(Path.Combine(shop, "keys.pdf"), "keys");
File.WriteAllText(Path.Combine(etc, "shop.pdf"), "settings");

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

// --- snippet statements ---
app.MapGet("/invoices", (string name) =>
{
    var path = Path.GetFullPath(Path.Combine(root, name));

    return path.StartsWith(root, StringComparison.Ordinal)
        ? Results.File(path, "application/pdf")
        : Results.NotFound();
});
// --- end snippet statements ---

app.MapGet("/fixed", (string name) =>
{
    var path = Path.GetFullPath(Path.Combine(root, name));

    return path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
        ? Results.File(path, "application/pdf")
        : Results.NotFound();
});

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var sibling = await GetAsync("/invoices", "../invoices-old/1.pdf");
var above = await GetAsync("/invoices", "../keys.pdf");
var absolute = await GetAsync("/invoices", Path.Combine(etc, "shop.pdf"));
var controls = await GetAsync("/invoices", "1.pdf") == "200 invoice"
    && await GetAsync("/fixed", "1.pdf") == "200 invoice"
    && await GetAsync("/fixed", "../invoices-old/1.pdf") == "404";
await app.StopAsync();
Directory.Delete(shop, recursive: true);
Directory.Delete(etc, recursive: true);

var observed = $"sibling folder [{sibling}], folder above [{above}], absolute name [{absolute}], controls {(controls ? "hold" : "fail")}";
var options = new Dictionary<string, bool>
{
    ["a"] = sibling == "200 old invoice",
    ["b"] = above == "200 keys",
    ["c"] = absolute == "200 settings",
    ["d"] = (sibling, above, absolute) == ("404", "404", "404"),
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL input-sanitization-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS input-sanitization-002: {observed}; only option {marked} matches");
return 0;

async Task<string> GetAsync(string path, string name)
{
    using var response = await client.GetAsync($"{path}?name={Uri.EscapeDataString(name)}");
    return $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}".TrimEnd();
}
