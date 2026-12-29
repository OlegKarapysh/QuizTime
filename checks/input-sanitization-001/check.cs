#:sdk Microsoft.NET.Sdk.Web

// Check for input-sanitization-001 (marked answer: c).
// Runs the question's endpoint unchanged on Kestrel (Production, a loopback port). A temporary folder stands in for
// /srv/shop: it holds keys.pdf and the invoices folder that is root. Each option's request is sent exactly as written,
// and an option matches if its request returns the content of keys.pdf; option d matches if none does.
// As a control, the same request against an endpoint that checks the resolved path must not get the file.

const string marked = "c";
const string secret = "the keys";

var shop = Directory.CreateTempSubdirectory("shop-").FullName;
var root = Path.Combine(shop, "invoices");
Directory.CreateDirectory(root);
File.WriteAllText(Path.Combine(shop, "keys.pdf"), secret);
File.WriteAllText(Path.Combine(root, "1.pdf"), "invoice 1");

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

// --- snippet statements ---
app.MapGet("/invoices", (string name) =>
{
    if (name.Contains(".."))
    {
        return Results.BadRequest();
    }

    var path = Path.Combine(root, name);
    return Results.File(path, "application/pdf");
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
using var client = new HttpClient();
var absolute = Path.Combine(shop, "keys.pdf");
var a = await GetAsync("/invoices?name=../keys.pdf");
var b = await GetAsync("/invoices?name=%2e%2e/keys.pdf");
var c = await GetAsync($"/invoices?name={absolute}");
var invoice = await GetAsync("/invoices?name=1.pdf");
var fixedAbsolute = await GetAsync($"/fixed?name={absolute}");
var fixedInvoice = await GetAsync("/fixed?name=1.pdf");
await app.StopAsync();
Directory.Delete(shop, recursive: true);

var controls = invoice == "200 invoice 1" && fixedInvoice == invoice && fixedAbsolute.StartsWith("404");
var observed = $"a [{a}], b [{b}], c [{c}], resolved-path control [{fixedAbsolute}]";
var options = new Dictionary<string, bool>
{
    ["a"] = a == $"200 {secret}",
    ["b"] = b == $"200 {secret}",
    ["c"] = c == $"200 {secret}",
    ["d"] = !new[] { a, b, c }.Contains($"200 {secret}"),
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL input-sanitization-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS input-sanitization-001: {observed}; only option {marked} matches");
return 0;

// Sends the address as written: Uri would otherwise decode %2e itself.
async Task<string> GetAsync(string pathAndQuery)
{
    var asWritten = new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true };
    using var response = await client.GetAsync(new Uri(app.Urls.First() + pathAndQuery, asWritten));
    return $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}".TrimEnd();
}
