#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for filters-001 (marked answer: a, b).
// Runs the question's app on Kestrel in Production with bearer tokens as the authentication scheme and a wwwroot that
// has a logo.png, sends the five requests and records the status and whether the filter counted.

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

string[] marked = ["a", "b"];

var webRoot = Directory.CreateTempSubdirectory("wwwroot").FullName;
File.WriteAllText(Path.Combine(webRoot, "logo.png"), "logo");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production", WebRootPath = webRoot });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddAuthentication().AddBearerToken();
builder.Services.AddAuthorization();

// --- snippet statements ---
builder.Services.AddControllers(o => o.Filters.Add<CountFilter>());

var app = builder.Build();

app.UseStaticFiles();
app.UseAuthorization();
app.MapControllers();
// --- end snippet statements ---

await app.StartAsync();
using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var a = await GetAsync("/orders/17");
var b = await GetAsync("/orders/99");
var c = await GetAsync("/ordrs/17");
var d = await GetAsync("/orders/all");
var e = await GetAsync("/logo.png");
await app.StopAsync();
Directory.Delete(webRoot, recursive: true);

var observed = $"status and counted: a {a}, b {b}, c {c}, d {d}, e {e}";
var expected = (a.Status, b.Status, c.Status, d.Status, e.Status) == (200, 404, 404, 401, 200);
var options = new Dictionary<string, bool>
{
    ["a"] = expected && a.Counted,
    ["b"] = expected && b.Counted,
    ["c"] = expected && c.Counted,
    ["d"] = expected && d.Counted,
    ["e"] = expected && e.Counted,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (!matching.SequenceEqual(marked))
{
    Console.Error.WriteLine($"FAIL filters-001: {observed}; true options [{string.Join(", ", matching)}]; marked [{string.Join(", ", marked)}]");
    return 1;
}

Console.WriteLine($"PASS filters-001: {observed}; exactly the marked options [{string.Join(", ", marked)}] are true");
return 0;

async Task<(int Status, bool Counted)> GetAsync(string path)
{
    var before = CountFilter.Count;
    using var response = await http.GetAsync(path);
    return ((int)response.StatusCode, CountFilter.Count > before);
}

public class CountFilter : IActionFilter
{
    public static int Count;

    public void OnActionExecuting(ActionExecutingContext context) => Count++;

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }
}

// --- snippet types ---
[ApiController]
[Route("orders")]
public class OrdersController : ControllerBase
{
    [HttpGet("{id:int}")]
    public IActionResult Get(int id) => id == 17 ? Ok("Order 17") : NotFound();

    [Authorize]
    [HttpGet("all")]
    public IActionResult All() => Ok("All orders");
}
