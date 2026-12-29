#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for controllers-002 (marked answer: d).
// Runs the question's controller unchanged on Kestrel (Production, default MVC options) and posts an order. A middleware
// records the exception. As a control, the same app with SuppressAsyncSuffixInActionNames = false must answer 201 with
// the Location of the order, so the suffix is what decides.

using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;

const string marked = "d";

var question = await PostAsync(_ => { });
var control = await PostAsync(options => options.SuppressAsyncSuffixInActionNames = false);

var observed = $"default options [{question}], suffix kept [{control}]";
var controls = control == new Result(true, 201, "/orders/7", 1, "");
var options = new Dictionary<string, bool>
{
    ["a"] = question is { Status: 201, Location: "/orders/7", Saved: 1 },
    ["b"] = question is { Status: 201, Location: "", Saved: 1 },
    ["c"] = question is { Started: false, Saved: 0 },
    ["d"] = question is { Status: 500, Saved: 1, Error: "InvalidOperationException: No route matches the supplied values." },
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL controllers-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS controllers-002: {observed}; only option {marked} matches");
return 0;

static async Task<Result> PostAsync(Action<MvcOptions> configure)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddSingleton<OrderStore>();
    builder.Services.AddControllers(configure).AddApplicationPart(typeof(OrdersController).Assembly);
    await using var app = builder.Build();
    var store = app.Services.GetRequiredService<OrderStore>();
    var error = "";
    app.Use(async (context, next) =>
    {
        try
        {
            await next(context);
        }
        catch (Exception e)
        {
            error = $"{e.GetType().Name}: {e.Message}";
            throw;
        }
    });

    try
    {
        app.MapControllers();
        await app.StartAsync();
    }
    catch (InvalidOperationException e)
    {
        return new Result(false, 0, "", store.Orders.Count, e.Message);
    }

    using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    using var response = await client.PostAsJsonAsync("/orders", new Order(7, "Tea"));
    await app.StopAsync();
    return new Result(true, (int)response.StatusCode, response.Headers.Location?.AbsolutePath ?? "", store.Orders.Count, error);
}

record Result(bool Started, int Status, string Location, int Saved, string Error);

public record Order(int Id, string Product);

public class OrderStore
{
    public List<Order> Orders { get; } = [];

    public Task AddAsync(Order order)
    {
        Orders.Add(order);
        return Task.CompletedTask;
    }

    public Task<Order?> FindAsync(int id) => Task.FromResult(Orders.Find(order => order.Id == id));
}

// --- snippet types ---
[ApiController]
[Route("orders")]
public class OrdersController(OrderStore store) : ControllerBase
{
    [HttpGet("{id:int}")]
    public async Task<ActionResult<Order>> GetOrderAsync(int id) =>
        await store.FindAsync(id) is { } order ? order : NotFound();

    [HttpPost]
    public async Task<ActionResult<Order>> CreateOrderAsync(Order order)
    {
        await store.AddAsync(order);
        return CreatedAtAction(nameof(GetOrderAsync), new { id = order.Id }, order);
    }
}
