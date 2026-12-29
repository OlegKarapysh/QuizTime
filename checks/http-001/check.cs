#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for http-001 (marked answers: b, d).
// Runs the question's endpoints unchanged on Kestrel (Production, a loopback port). Each option's request is sent once
// and then again, and the stored data is compared after each. An option is right if the first request changes the data
// and the second doesn't. As a control, a PATCH-like endpoint that sets the stock must be repeatable.

using System.Text;
using System.Text.Json;

string[] marked = ["b", "d"];

List<Order> orders = [new Order("Coffee")];
Dictionary<int, Address> addresses = new() { [7] = new Address("Old Street 1") };
Dictionary<int, int> stock = new() { [3] = 42 };
Dictionary<int, string> carts = new() { [12] = "tea, honey" };

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
await using var app = builder.Build();

// --- snippet statements ---
app.MapPost("/orders", (Order order) => orders.Add(order));

app.MapPut("/orders/{id:int}/address", (int id, Address address) =>
    addresses[id] = address);

app.MapPatch("/products/{id:int}/stock", (int id, StockChange change) =>
    stock[id] += change.By);

app.MapDelete("/carts/{id:int}", (int id) => carts.Remove(id));
// --- end snippet statements ---

app.MapPatch("/control/{id:int}/stock", (int id, StockLevel level) => stock[id] = level.Value);

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var results = new Dictionary<string, (bool Changed, bool ChangedAgain)>
{
    ["a"] = await SendTwiceAsync("POST", "/orders", "{\"product\":\"Tea\"}"),
    ["b"] = await SendTwiceAsync("PUT", "/orders/7/address", "{\"street\":\"New Street 2\"}"),
    ["c"] = await SendTwiceAsync("PATCH", "/products/3/stock", "{\"by\":-1}"),
    ["d"] = await SendTwiceAsync("DELETE", "/carts/12", null),
};
var control = await SendTwiceAsync("PATCH", "/control/3/stock", "{\"value\":17}");
await app.StopAsync();

var controls = control == (true, false) && results.Values.All(r => r.Changed);
var observed = "changed by the second request: " + string.Join(", ", results.Select(r => $"{r.Key} {r.Value.ChangedAgain}"))
    + $"; setting the stock {control.ChangedAgain}";
var matching = results.Where(r => controls && !r.Value.ChangedAgain).Select(r => r.Key).ToArray();

if (!matching.SequenceEqual(marked))
{
    Console.Error.WriteLine($"FAIL http-001: {observed}; repeatable options [{string.Join(", ", matching)}]; marked [{string.Join(", ", marked)}]");
    return 1;
}

Console.WriteLine($"PASS http-001: {observed}; exactly the marked options [{string.Join(", ", marked)}] can be repeated");
return 0;

async Task<(bool Changed, bool ChangedAgain)> SendTwiceAsync(string method, string path, string? json)
{
    var before = Data();
    await SendAsync(method, path, json);
    var once = Data();
    await SendAsync(method, path, json);
    return (once != before, Data() != once);
}

async Task SendAsync(string method, string path, string? json)
{
    using var request = new HttpRequestMessage(new HttpMethod(method), path);
    if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
    using var response = await client.SendAsync(request);
    response.EnsureSuccessStatusCode();
}

string Data() => JsonSerializer.Serialize(new { orders, addresses, stock, carts });

record Order(string Product);

record Address(string Street);

record StockChange(int By);

record StockLevel(int Value);
