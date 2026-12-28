#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for minimal-apis-003 (marked answer: d).
// Runs the question's app on Kestrel in Production and sends the POST without a body. As controls, the body {} must
// return 200 (the parameter is the JSON body), [FromServices] must return 500 (that is what a failed service lookup
// looks like), and a handler that takes IShippingService must return 200.

using System.Text;
using Microsoft.AspNetCore.Mvc;

const string marked = "d";

var builder = NewBuilder();

// --- snippet statements ---
builder.Services.AddScoped<IShippingService, ShippingService>();
var app = builder.Build();

app.MapPost("/orders/{id:int}/ship",
    (int id, ShippingService shipping) => shipping.Ship(id));
// --- end snippet statements ---

app.MapPost("/explicit/{id:int}/ship", (int id, [FromServices] ShippingService shipping) => shipping.Ship(id));
app.MapPost("/fixed/{id:int}/ship", (int id, IShippingService shipping) => shipping.Ship(id));

var started = true;
string noBody = "", emptyObject = "", explicitService = "", fixedHandler = "";
try
{
    await app.StartAsync();
    using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    noBody = await PostAsync(http, "/orders/7/ship", null);
    emptyObject = await PostAsync(http, "/orders/7/ship", new StringContent("{}", Encoding.UTF8, "application/json"));
    explicitService = await PostAsync(http, "/explicit/7/ship", null);
    fixedHandler = await PostAsync(http, "/fixed/7/ship", null);
    await app.StopAsync();
}
catch (InvalidOperationException)
{
    started = false;
}

var observed = $"started {started}; no body [{noBody}], body {{}} [{emptyObject}], [FromServices] [{explicitService}], IShippingService [{fixedHandler}]";
var controls = (emptyObject, explicitService, fixedHandler) == ("200 Order 7 shipped", "500", "200 Order 7 shipped");
var options = new Dictionary<string, bool>
{
    ["a"] = started && controls && noBody.StartsWith("200"),
    ["b"] = !started,
    ["c"] = started && controls && noBody.StartsWith("500"),
    ["d"] = started && controls && noBody.StartsWith("400"),
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL minimal-apis-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS minimal-apis-003: {observed}; only option {marked} matches");
return 0;

static WebApplicationBuilder NewBuilder()
{
    var b = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    b.Logging.ClearProviders();
    b.WebHost.UseUrls("http://127.0.0.1:0");
    return b;
}

static async Task<string> PostAsync(HttpClient http, string url, HttpContent? body)
{
    using var response = await http.PostAsync(url, body);
    return $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}".Trim();
}

// --- snippet types ---
interface IShippingService
{
    string Ship(int orderId);
}

class ShippingService : IShippingService
{
    public string Ship(int orderId) => $"Order {orderId} shipped";
}
