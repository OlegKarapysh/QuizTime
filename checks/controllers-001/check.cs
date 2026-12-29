#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for controllers-001 (marked answer: b).
// Runs the question's controller unchanged on Kestrel (Production, default options) and asks for an order that doesn't
// exist. As controls, an order that exists is a 200, Ok(null) is a 204 too, and the explanation's fix gives a 404 with
// problem details.

using Microsoft.AspNetCore.Mvc;

const string marked = "b";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddSingleton<OrderStore>();
builder.Services.AddControllers().AddApplicationPart(typeof(OrdersController).Assembly);
await using var app = builder.Build();
app.MapControllers();
await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

var missing = await GetAsync("/orders/999");
var controls = (await GetAsync("/orders/1")) is (200, "{\"id\":1}", _)
    && (await GetAsync("/control/ok/999")) is (204, "", null)
    && (await GetAsync("/control/fixed/999")) is (404, _, "application/problem+json")
    && (await GetAsync("/control/fixed/1")) is (200, "{\"id\":1}", _);
await app.StopAsync();

var observed = $"{missing.Status} with body \"{missing.Body}\", controls {(controls ? "hold" : "fail")}";
var options = new Dictionary<string, bool>
{
    ["a"] = missing is (404, _, "application/problem+json"),
    ["b"] = missing is (204, "", _),
    ["c"] = missing is (200, "null", _),
    ["d"] = missing.Status == 500,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL controllers-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS controllers-001: {observed}; only option {marked} matches");
return 0;

async Task<(int Status, string Body, string? Type)> GetAsync(string path)
{
    using var response = await client.GetAsync(path);
    return ((int)response.StatusCode, await response.Content.ReadAsStringAsync(), response.Content.Headers.ContentType?.MediaType);
}

public record Order(int Id);

public class OrderStore
{
    public Order? Find(int id) => id == 1 ? new Order(1) : null;
}

[ApiController]
[Route("control")]
public class ControlController(OrderStore store) : ControllerBase
{
    [HttpGet("ok/{id:int}")]
    public IActionResult GetOk(int id) => Ok(store.Find(id));

    [HttpGet("fixed/{id:int}")]
    public ActionResult<Order> GetFixed(int id)
    {
        return store.Find(id) is { } order ? order : NotFound();
    }
}

// --- snippet types ---
[ApiController]
[Route("orders")]
public class OrdersController(OrderStore store) : ControllerBase
{
    [HttpGet("{id:int}")]
    public Order? Get(int id) => store.Find(id);
}
