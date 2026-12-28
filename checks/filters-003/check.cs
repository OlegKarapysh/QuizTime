#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for filters-003 (marked answer: d).
// Runs the question's pipeline and one variant per option on Kestrel in Production. /orders throws in an action; the
// same path without a tenant header throws in the middleware. Records the status and body of both.

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

const string marked = "d";

var builder = CreateBuilder();

// --- snippet statements ---
builder.Services.AddControllers(o => o.Filters.Add<JsonErrorFilter>());

var app = builder.Build();

app.UseMiddleware<TenantMiddleware>();
app.MapControllers();
// --- end snippet statements ---

var question = await RequestAsync(app);
var a = await RunAsync(builder => Standard(builder, o => o.Filters.Add<JsonErrorFilter>(int.MinValue)));
var b = await RunAsync(builder =>
{
    builder.Services.AddControllers(o => o.Filters.Add<JsonErrorFilter>());
    var app = builder.Build();
    app.MapControllers();
    app.UseMiddleware<TenantMiddleware>();
    return app;
});
var c = await RunAsync(builder => Standard(builder, o => o.Filters.Add<AsyncJsonErrorFilter>()));
var d = await RunAsync(builder => Standard(builder, o => o.Filters.Add<JsonErrorFilter>(), app =>
    app.UseExceptionHandler(errors => errors.Run(context => context.Response.WriteAsJsonAsync(new { error = "Unexpected error" })))));

const string json = "500 {\"error\":\"Unexpected error\"}";
var observed = $"action, middleware: question [{question}], a [{a}], b [{b}], c [{c}], d [{d}]";
var bug = question == $"{json}, 500 empty";
var options = new Dictionary<string, bool>
{
    ["a"] = bug && a == $"{json}, {json}",
    ["b"] = bug && b == $"{json}, {json}",
    ["c"] = bug && c == $"{json}, {json}",
    ["d"] = bug && d == $"{json}, {json}",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL filters-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS filters-003: {observed}; only option {marked} matches");
return 0;

static WebApplication Standard(WebApplicationBuilder builder, Action<MvcOptions> configure, Action<WebApplication>? first = null)
{
    builder.Services.AddControllers(configure);
    var app = builder.Build();
    first?.Invoke(app);
    app.UseMiddleware<TenantMiddleware>();
    app.MapControllers();
    return app;
}

static async Task<string> RunAsync(Func<WebApplicationBuilder, WebApplication> build) => await RequestAsync(build(CreateBuilder()));

static WebApplicationBuilder CreateBuilder()
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    return builder;
}

static async Task<string> RequestAsync(WebApplication app)
{
    await using var running = app;
    await app.StartAsync();
    using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    using var withTenant = new HttpRequestMessage(HttpMethod.Get, "/orders") { Headers = { { "X-Tenant", "shop" } } };
    using var action = await http.SendAsync(withTenant);
    using var middleware = await http.GetAsync("/orders");
    return $"{await DescribeAsync(action)}, {await DescribeAsync(middleware)}";
}

static async Task<string> DescribeAsync(HttpResponseMessage response)
{
    var body = await response.Content.ReadAsStringAsync();
    return $"{(int)response.StatusCode} {(body == "" ? "empty" : body)}";
}

public class TenantMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context) =>
        context.Request.Headers.ContainsKey("X-Tenant") ? next(context) : throw new InvalidOperationException("No tenant.");
}

public class AsyncJsonErrorFilter : IAsyncExceptionFilter
{
    public Task OnExceptionAsync(ExceptionContext context)
    {
        context.Result = new JsonResult(new { error = "Unexpected error" }) { StatusCode = 500 };
        return Task.CompletedTask;
    }
}

[ApiController]
[Route("orders")]
public class OrdersController : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => throw new InvalidOperationException("The action failed.");
}

// --- snippet types ---
public class JsonErrorFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context) =>
        context.Result = new JsonResult(new { error = "Unexpected error" })
        {
            StatusCode = 500
        };
}
