#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for rest-004 (marked answer: b).
// Runs the question's endpoint and one endpoint per option on Kestrel. Option c calls the question's endpoint with the
// other content type. An option matches if a request with only a price leaves the stock alone and a request with only
// a stock of 0 sets it and leaves the price alone. The question's endpoint must lose the stock and handle a full body.

using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

const string marked = "b";

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var products = new Dictionary<int, Product>();

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
await using var app = builder.Build();

#pragma warning disable format
// --- snippet statements ---
app.MapPatch("/products/{id:int}", (int id, ProductChange change) =>
{
    var product = products[id];
    product.Price = change.Price;
    product.Stock = change.Stock;
    return product;
});
// --- end snippet statements ---
#pragma warning restore format

app.MapPatch("/a/products/{id:int}", (int id, ProductChange change) =>
{
    var product = products[id];
    if (change.Price != 0) product.Price = change.Price;
    if (change.Stock != 0) product.Stock = change.Stock;
    return product;
});
app.MapPatch("/b/products/{id:int}", (int id, NullableChange change) =>
{
    var product = products[id];
    if (change.Price is not null) product.Price = change.Price.Value;
    if (change.Stock is not null) product.Stock = change.Stock.Value;
    return product;
});
app.MapPatch("/d/products/{id:int}", (int id, RequiredChange change) =>
{
    var product = products[id];
    product.Price = change.Price;
    product.Stock = change.Stock;
    return product;
});
await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

const string onlyPrice = """{"price":120}""";
const string onlyStock = """{"stock":0}""";
var original = await PatchAsync("", onlyPrice);
var full = await PatchAsync("", """{"price":120,"stock":3}""");
var results = new Dictionary<string, (string Price, string Stock)>
{
    ["a"] = (await PatchAsync("/a", onlyPrice), await PatchAsync("/a", onlyStock)),
    ["b"] = (await PatchAsync("/b", onlyPrice), await PatchAsync("/b", onlyStock)),
    ["c"] = (await PatchAsync("", onlyPrice, "application/merge-patch+json"), await PatchAsync("", onlyStock, "application/merge-patch+json")),
    ["d"] = (await PatchAsync("/d", onlyPrice), await PatchAsync("/d", onlyStock)),
};
await app.StopAsync();

var controls = original == "200: 120 and 0" && full == "200: 120 and 3";
var observed = $"from 100 and 5, only a price: [{original}]; "
    + string.Join("; ", results.Select(r => $"{r.Key}: [{r.Value.Price}], only a stock of 0 [{r.Value.Stock}]"));
var matching = results.Where(r => controls && r.Value == ("200: 120 and 5", "200: 100 and 0")).Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL rest-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS rest-004: {observed}; only option {marked} matches");
return 0;

// Sends one change to a product with price 100 and stock 5; returns the status and the product's values afterwards.
async Task<string> PatchAsync(string prefix, string body, string contentType = "application/json")
{
    products[7] = new Product { Price = 100, Stock = 5 };
    using var content = new StringContent(body, Encoding.UTF8, contentType);
    using var response = await client.PatchAsync($"{prefix}/products/7", content);
    return $"{(int)response.StatusCode}: {products[7].Price} and {products[7].Stock}";
}

record NullableChange(decimal? Price, int? Stock);

record RequiredChange([property: JsonRequired] decimal Price, [property: JsonRequired] int Stock);

class Product
{
    public decimal Price { get; set; }
    public int Stock { get; set; }
}

// --- snippet types ---
record ProductChange(decimal Price, int Stock);
