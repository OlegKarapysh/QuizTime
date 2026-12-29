#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for model-binding-validation-002 (marked answer: a).
// Runs the question's app on Kestrel and posts a quantity of 0. As controls, the same endpoint with AddValidation and
// the same type in an [ApiController] action must both answer 400 with an error for Quantity.

using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.AspNetCore.Mvc;

const string marked = "a";

var builder = NewBuilder();

// --- snippet statements ---
var app = builder.Build();

app.MapPost("/orders", (CreateOrder order) =>
    Results.Ok($"{order.Quantity} x {order.Sku}"));
// --- end snippet statements ---

var question = await PostAsync(app, "/orders");

var validating = NewBuilder();
validating.Services.AddValidation();
var validatingApp = validating.Build();
validatingApp.MapPost("/orders", (CreateOrder order) => Results.Ok($"{order.Quantity} x {order.Sku}"));
var withValidation = await PostAsync(validatingApp, "/orders");

var mvc = NewBuilder();
mvc.Services.AddControllers().AddApplicationPart(typeof(OrdersController).Assembly);
var mvcApp = mvc.Build();
mvcApp.MapControllers();
var controller = await PostAsync(mvcApp, "/controller/orders");

var observed = $"question {question.Status} {question.Body}; AddValidation {withValidation.Status}, [ApiController] {controller.Status}";
var controls = withValidation.Status == 400 && withValidation.Body.Contains("Quantity")
    && controller.Status == 400 && controller.Body.Contains("Quantity");
var options = new Dictionary<string, bool>
{
    ["a"] = controls && question == (200, "\"0 x A-1\""),
    ["b"] = controls && question.Status == 400 && question.Body.Contains("Quantity"),
    ["c"] = controls && question.Status == 400 && !question.Body.Contains("Quantity"),
    ["d"] = controls && question.Status == 500,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL model-binding-validation-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS model-binding-validation-002: {observed}; only option {marked} matches");
return 0;

static WebApplicationBuilder NewBuilder()
{
    var b = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    b.Logging.ClearProviders();
    b.WebHost.UseUrls("http://127.0.0.1:0");
    return b;
}

static async Task<(int Status, string Body)> PostAsync(WebApplication app, string url)
{
    await using var _ = app;
    await app.StartAsync();
    using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    using var body = new StringContent("{\"sku\":\"A-1\",\"quantity\":0}", Encoding.UTF8, "application/json");
    using var response = await http.PostAsync(url, body);
    var result = ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    await app.StopAsync();
    return result;
}

[ApiController]
public class OrdersController : ControllerBase
{
    [HttpPost("/controller/orders")]
    public IActionResult Create(CreateOrder order) => Ok($"{order.Quantity} x {order.Sku}");
}

// --- snippet types ---
public record CreateOrder(
    [Required] string Sku,
    [Range(1, 100)] int Quantity);
