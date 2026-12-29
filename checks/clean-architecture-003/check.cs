#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for clean-architecture-003 (marked answer: b).
// Sends an order with quantity 0 to the question's endpoint, which must answer 400, and runs the question's import with
// the same order, which must store it. Each wrong option gets its own counterexample: a query string value with the
// same attribute (a), the same call to PlaceAsync inside a request (c), and an import that ends without any error (d).

using System.ComponentModel.DataAnnotations;
using System.Net.Http.Json;

const string marked = "b";

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
var log = new WarningCounter();
builder.Logging.AddProvider(log);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddSingleton<Store>();
builder.Services.AddScoped<OrderService>();

#pragma warning disable format
// --- snippet statements ---
builder.Services.AddValidation();
var app = builder.Build();

app.MapPost("/orders", async (NewOrder order, OrderService orders) =>
{
    await orders.PlaceAsync(order);
    return Results.Ok();
});

// runs every night with the orders from a partner's file
async Task ImportAsync(List<NewOrder> partnerOrders, OrderService orders)
{
    foreach (var order in partnerOrders)
        await orders.PlaceAsync(order);
}
// --- end snippet statements ---
#pragma warning restore format

app.MapGet("/by-query", ([Range(1, 100)] int quantity) => quantity);
app.MapPost("/place-directly", async (OrderService orders) => await orders.PlaceAsync(new NewOrder(1, 0)));
await app.StartAsync();
var store = app.Services.GetRequiredService<Store>();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

using var valid = await client.PostAsJsonAsync("/orders", new NewOrder(1, 5));
using var invalid = await client.PostAsJsonAsync("/orders", new NewOrder(1, 0));
var storedByEndpoint = store.TakeQuantities();
using var byQuery = await client.GetAsync("/by-query?quantity=0");
using var direct = await client.PostAsync("/place-directly", null);
var storedInRequest = store.TakeQuantities();

var importError = "none";
await using (var scope = app.Services.CreateAsyncScope())
{
    try
    {
        await ImportAsync([new NewOrder(1, 0)], scope.ServiceProvider.GetRequiredService<OrderService>());
    }
    catch (Exception e)
    {
        importError = e.GetType().Name;
    }
}

var storedByImport = store.TakeQuantities();
await app.StopAsync();

var controls = (int)valid.StatusCode == 200 && storedByEndpoint == "5" && storedByImport == "0";
var observed = $"the endpoint answers {(int)valid.StatusCode} for quantity 5 and {(int)invalid.StatusCode} for 0 and stores [{storedByEndpoint}]; "
    + $"a query string with 0 gets {(int)byQuery.StatusCode}; PlaceAsync with 0 inside a request gets {(int)direct.StatusCode} and stores [{storedInRequest}]; "
    + $"the import stores [{storedByImport}], error: {importError}, warnings logged: {log.Count}";
var options = new Dictionary<string, bool>
{
    ["a"] = (int)byQuery.StatusCode == 200,
    ["b"] = (int)invalid.StatusCode == 400 && storedInRequest == "0",
    ["c"] = storedInRequest == "",
    ["d"] = importError != "none" || log.Count > 0,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL clean-architecture-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS clean-architecture-003: {observed}; only option {marked} matches");
return 0;

class Store
{
    public List<int> Quantities { get; } = [];

    public string TakeQuantities()
    {
        var text = string.Join(", ", Quantities);
        Quantities.Clear();
        return text;
    }
}

class OrderService(Store store)
{
    public Task PlaceAsync(NewOrder order)
    {
        store.Quantities.Add(order.Quantity);
        return Task.CompletedTask;
    }
}

class WarningCounter : ILoggerProvider, ILogger
{
    public int Count { get; private set; }

    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Count++;
    public void Dispose()
    {
    }
}

// --- snippet types ---
public record NewOrder(int ProductId, [Range(1, 100)] int Quantity);
