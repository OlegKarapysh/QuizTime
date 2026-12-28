#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for filters-002 (marked answer: a, c).
// Runs the question's controller on Kestrel in Production with the question's filter and with one filter per option,
// posts quantity 5 and quantity 0 and counts the log entries of each. For option d the filter comes from the attribute
// on an action of a second controller.

using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

string[] marked = ["a", "c"];

var builder = CreateBuilder();

// --- snippet statements ---
builder.Services.AddControllers(o => o.Filters.Add<AuditFilter>());
// --- end snippet statements ---

var question = await PostAsync(builder);
var a = await RunAsync(builder => builder.Services.AddControllers(o => o.Filters.Add<ResourceAudit>()));
var b = await RunAsync(builder => builder.Services.AddControllers(o => o.Filters.Add<ExecutedAudit>()));
var c = await RunAsync(builder => builder.Services.AddControllers(o => o.Filters.Add<ResultAudit>()));
var d = await RunAsync(builder => builder.Services.AddControllers(), "/attributed-orders");
var e = await RunAsync(builder => builder.Services.AddControllers(o => o.Filters.Add<ExceptionAudit>()));

var observed = $"status/entries for quantity 5 and 0: question {question}, a {a}, b {b}, c {c}, d {d}, e {e}";
var bug = question == "200/1 400/0";
var options = new Dictionary<string, bool>
{
    ["a"] = bug && a == "200/1 400/1",
    ["b"] = bug && b == "200/1 400/1",
    ["c"] = bug && c == "200/1 400/1",
    ["d"] = bug && d == "200/1 400/1",
    ["e"] = bug && e == "200/1 400/1",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (!matching.SequenceEqual(marked))
{
    Console.Error.WriteLine($"FAIL filters-002: {observed}; true options [{string.Join(", ", matching)}]; marked [{string.Join(", ", marked)}]");
    return 1;
}

Console.WriteLine($"PASS filters-002: {observed}; exactly the marked options [{string.Join(", ", marked)}] are true");
return 0;

static async Task<string> RunAsync(Action<WebApplicationBuilder> addControllers, string path = "/orders")
{
    var builder = CreateBuilder();
    addControllers(builder);
    return await PostAsync(builder, path);
}

static WebApplicationBuilder CreateBuilder()
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddSingleton<AuditLog>();
    return builder;
}

static async Task<string> PostAsync(WebApplicationBuilder builder, string path = "/orders")
{
    await using var app = builder.Build();
    app.MapControllers();
    var log = app.Services.GetRequiredService<AuditLog>();
    await app.StartAsync();
    using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    using var valid = await http.PostAsJsonAsync(path, new { quantity = 5 });
    var entries = log.Entries;
    using var invalid = await http.PostAsJsonAsync(path, new { quantity = 0 });
    return $"{(int)valid.StatusCode}/{entries} {(int)invalid.StatusCode}/{log.Entries - entries}";
}

public class AuditLog
{
    public int Entries { get; private set; }

    public void Write(string entry) => Entries++;
}

public class ResourceAudit(AuditLog log) : IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context) => log.Write(context.HttpContext.Request.Path);

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}

public class ExecutedAudit(AuditLog log) : IActionFilter
{
    public void OnActionExecuting(ActionExecutingContext context)
    {
    }

    public void OnActionExecuted(ActionExecutedContext context) => log.Write(context.HttpContext.Request.Path);
}

public class ResultAudit(AuditLog log) : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context) => log.Write(context.HttpContext.Request.Path);

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}

public class ExceptionAudit(AuditLog log) : IExceptionFilter
{
    public void OnException(ExceptionContext context) => log.Write(context.HttpContext.Request.Path);
}

[ApiController]
[Route("attributed-orders")]
public class AttributedOrdersController : ControllerBase
{
    [HttpPost]
    [TypeFilter<AuditFilter>]
    public IActionResult Create(OrderRequest order) => Ok();
}

// --- snippet types ---
public class AuditFilter(AuditLog log) : IActionFilter
{
    public void OnActionExecuting(ActionExecutingContext context) =>
        log.Write(context.HttpContext.Request.Path);

    public void OnActionExecuted(ActionExecutedContext context) { }
}

[ApiController]
[Route("orders")]
public class OrdersController : ControllerBase
{
    [HttpPost]
    public IActionResult Create(OrderRequest order) => Ok();
}

public record OrderRequest([Range(1, 100)] int Quantity);
