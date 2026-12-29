#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for controllers-003 (marked answer: a).
// Starts an app (Production, default options) that has only the question's controller, unchanged, and posts an order with
// the code in the query string. Option a matches if the app throws before it listens. As controls, the same action with
// [FromQuery] on the discount works, and without [ApiController] the code comes from the query string.

using System.Net.Http.Json;
using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;

const string marked = "a";

var question = await PostAsync(typeof(OrdersController));
var withFromQuery = await PostAsync(typeof(FixedController));
var withoutAttribute = await PostAsync(typeof(PlainController));

var controls = withFromQuery == "200 Tea with SPRING" && withoutAttribute == "200  with SPRING";
var observed = $"question [{question}], with [FromQuery] [{withFromQuery}], without [ApiController] [{withoutAttribute}]";
var options = new Dictionary<string, bool>
{
    ["a"] = question.StartsWith("fails at startup: ") && question.Contains("more than one parameter") && question.Contains("Order order") && question.Contains("Discount discount"),
    ["b"] = question == "200 Tea with SPRING",
    ["c"] = question.StartsWith("400"),
    ["d"] = question == "200 Tea with",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL controllers-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS controllers-003: {observed.ReplaceLineEndings(" ")}; only option {marked} matches");
return 0;

static async Task<string> PostAsync(Type controller)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddControllers().ConfigureApplicationPartManager(manager =>
    {
        manager.FeatureProviders.Clear();
        manager.FeatureProviders.Add(new OnlyController(controller));
    });
    await using var app = builder.Build();
    try
    {
        app.MapControllers();
        await app.StartAsync();
    }
    catch (InvalidOperationException e)
    {
        return $"fails at startup: {e.Message}";
    }

    using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    using var response = await client.PostAsJsonAsync("/orders?code=SPRING", new { product = "Tea" });
    var result = $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}".TrimEnd();
    await app.StopAsync();
    return result;
}

class OnlyController(Type type) : IApplicationFeatureProvider<ControllerFeature>
{
    public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature) =>
        feature.Controllers.Add(type.GetTypeInfo());
}

[ApiController]
[Route("orders")]
public class FixedController : ControllerBase
{
    [HttpPost]
    public string Create(Order order, [FromQuery] Discount discount) => $"{order.Product} with {discount.Code}";
}

[Route("orders")]
public class PlainController : ControllerBase
{
    [HttpPost]
    public string Create(Order order, Discount discount) => $"{order.Product} with {discount.Code}";
}

// --- snippet types ---
[ApiController]
[Route("orders")]
public class OrdersController : ControllerBase
{
    [HttpPost]
    public string Create(Order order, Discount discount) =>
        $"{order.Product} with {discount.Code}";
}

public class Order
{
    public string Product { get; set; } = "";
}

public class Discount
{
    public string Code { get; set; } = "";
}
