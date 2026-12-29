#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:package AngleSharp@1.11.3

// Check for xss-003 (marked answer: d).
// Runs the question's endpoints unchanged on Kestrel (Production, a loopback port), signs up "Smith & Sons", and reads
// the name in both places: the text of the page's heading, decoded by AngleSharp as a browser does, and the string in
// the JSON. Exactly one option must state both texts, and it must be the marked one.

using System.Text.Encodings.Web;
using System.Text.Json;
using AngleSharp.Html.Parser;

const string marked = "d";
var options = new Dictionary<string, (string Browser, string App)>
{
    ["a"] = ("Smith & Sons", "Smith & Sons"),
    ["b"] = ("Smith & Sons", "Smith &amp; Sons"),
    ["c"] = ("Smith &amp;amp; Sons", "Smith &amp; Sons"),
    ["d"] = ("Smith &amp; Sons", "Smith &amp; Sons"),
};

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddSingleton<CustomerStore>();
var app = builder.Build();

// --- snippet statements ---
app.MapPost("/customers", (NewCustomer customer, CustomerStore store) =>
    store.Add(HtmlEncoder.Default.Encode(customer.Name)));

app.MapGet("/customers/{id}", (int id, CustomerStore store) => Results.Content(
    $"<h1>{HtmlEncoder.Default.Encode(store.Get(id))}</h1>", "text/html"));

app.MapGet("/api/customers/{id}", (int id, CustomerStore store) =>
    new { name = store.Get(id) });
// --- end snippet statements ---

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
using var added = await client.PostAsJsonAsync("/customers", new { name = "Smith & Sons" });
added.EnsureSuccessStatusCode();
var id = await added.Content.ReadFromJsonAsync<int>();
var html = await client.GetStringAsync("/customers/1");
var browser = new HtmlParser().ParseDocument(html).QuerySelector("h1")!.TextContent;
using var json = JsonDocument.Parse(await client.GetStringAsync("/api/customers/1"));
var mobile = json.RootElement.GetProperty("name").GetString();
await app.StopAsync();

var observed = $"id {id}; page source {html}, shown as \"{browser}\"; the app gets \"{mobile}\"";
var matching = options.Where(o => o.Value.Browser == browser && o.Value.App == mobile).Select(o => o.Key).ToArray();

if (id != 1 || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL xss-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS xss-003: {observed}; only option {marked} matches");
return 0;

record NewCustomer(string Name);

class CustomerStore
{
    private readonly List<string> _names = [];

    public int Add(string name)
    {
        _names.Add(name);
        return _names.Count;
    }

    public string Get(int id) => _names[id - 1];
}
