#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for caching-003 (marked answer: c).
// Runs the question's endpoint on Kestrel and compares the three prices with every option. Control: computing the
// price in a local variable gives 90, 90, 100.

using Microsoft.Extensions.Caching.Memory;

const string marked = "c";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddMemoryCache();
var app = builder.Build();

// --- snippet statements ---
app.MapGet("/price", (bool vip, IMemoryCache cache) =>
{
    var product = cache.GetOrCreate("tea", _ => new Product { Price = 100 })!;

    if (vip)
    {
        product.Price -= 10;
    }

    return product.Price;
});
// --- end snippet statements ---

app.MapGet("/safe-price", (bool vip, IMemoryCache cache) =>
{
    var product = cache.GetOrCreate("coffee", _ => new Product { Price = 100 })!;
    return vip ? product.Price - 10 : product.Price;
});

await app.StartAsync();
using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var prices = await GetAsync("/price");
var control = await GetAsync("/safe-price");
await app.StopAsync();

var observed = $"{prices}; with a local variable {control}";
var options = new Dictionary<string, bool>
{
    ["a"] = prices == "90, 90, 100",
    ["b"] = prices == "90, 80, 100",
    ["c"] = prices == "90, 80, 80" && control == "90, 90, 100",
    ["d"] = prices == "90, 90, 90",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL caching-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS caching-003: {observed}; only option {marked} matches");
return 0;

async Task<string> GetAsync(string path) =>
    $"{await http.GetStringAsync($"{path}?vip=true")}, {await http.GetStringAsync($"{path}?vip=true")}, {await http.GetStringAsync($"{path}?vip=false")}";

class Product
{
    public int Price { get; set; }
}
