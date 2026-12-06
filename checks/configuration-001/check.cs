#:sdk Microsoft.NET.Sdk.Web

// Check for configuration-001 (marked answer: c).
// Runs the question's code unchanged on Kestrel (Production, a loopback port) with appsettings.json in a temp
// content root. It sends GET /markup, rewrites the file with MarkupPercent 35, reloads the configuration and sends
// GET /markup again. It passes only if exactly one option matches the second response and it is the marked one.
// Reload() does what the file watcher does after the save, without waiting on file-system timing; the check also
// asserts that the configuration itself now holds 35, so a stale IOptions value can't come from a missed reload.

using Microsoft.Extensions.Options;

var options = new Dictionary<string, string>
{
    ["a"] = "20 / 20",
    ["b"] = "35 / 35",
    ["c"] = "20 / 35",
    ["d"] = "35 / 20",
};
const string marked = "c";

var root = Directory.CreateTempSubdirectory("configuration-001-").FullName;
var settings = Path.Combine(root, "appsettings.json");
File.WriteAllText(settings, """{ "Pricing": { "MarkupPercent": 20 } }""");

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production", ContentRootPath = root });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");

// --- snippet statements ---
builder.Services.Configure<PricingOptions>(builder.Configuration.GetSection("Pricing"));
builder.Services.AddSingleton<PricingService>();

var app = builder.Build();
app.MapGet("/markup", (PricingService pricing) => pricing.Describe());
// --- end snippet statements ---

string first, second, configured;
await app.StartAsync();
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
{
    first = await client.GetStringAsync("/markup");
    File.WriteAllText(settings, """{ "Pricing": { "MarkupPercent": 35 } }""");
    ((IConfigurationRoot)app.Configuration).Reload();
    configured = app.Configuration["Pricing:MarkupPercent"] ?? "(missing)";
    second = await client.GetStringAsync("/markup");
}
await app.StopAsync();
Directory.Delete(root, recursive: true);

if (first != "20 / 20" || configured != "35")
{
    Console.Error.WriteLine($"FAIL configuration-001: first response \"{first}\", configuration after reload {configured}; expected \"20 / 20\" and 35");
    return 1;
}

var matching = options.Where(o => o.Value == second).Select(o => o.Key).ToArray();
if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL configuration-001: second response \"{second}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS configuration-001: \"{first}\" before the edit, \"{second}\" after it with configuration at {configured}; only option {marked} matches");
return 0;

// --- snippet types ---
public class PricingOptions
{
    public int MarkupPercent { get; set; }
}

public class PricingService(IOptions<PricingOptions> options, IOptionsMonitor<PricingOptions> monitor)
{
    public string Describe() => $"{options.Value.MarkupPercent} / {monitor.CurrentValue.MarkupPercent}";
}
