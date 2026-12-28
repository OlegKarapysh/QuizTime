#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for service-lifetimes-003 (marked answer: c).
// Runs the question's registrations on Kestrel in Development and in Production and calls /cart twice in each. As a
// control, the original AddSingleton<PriceCache>() must fail at startup in Development.

const string marked = "c";

var production = await RunAsync(CreateProductionApp());

var builder = CreateBuilder("Development");

// --- snippet statements ---
builder.Services.AddScoped<CurrentCart>();
builder.Services.AddSingleton(services =>
    new PriceCache(services.GetRequiredService<CurrentCart>()));

var app = builder.Build();

app.MapGet("/cart", (PriceCache prices) => prices.CartId);
// --- end snippet statements ---

var development = await RunAsync(app);
var original = StartOriginal();

var observed = $"Development {development}, Production {production}; without the factory Development {original}";
var setup = original == "doesn't start";
var options = new Dictionary<string, bool>
{
    ["a"] = setup && development == "two ids" && production == "two ids",
    ["b"] = setup && development == "same id" && production == "same id",
    ["c"] = setup && development == "two errors" && production == "same id",
    ["d"] = setup && development == "error, then an id" && production == "same id",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL service-lifetimes-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS service-lifetimes-003: {observed}; only option {marked} matches");
return 0;

// The question's registrations and endpoint once more, for the second environment.
static WebApplication CreateProductionApp()
{
    var builder = CreateBuilder("Production");
    builder.Services.AddScoped<CurrentCart>();
    builder.Services.AddSingleton(services => new PriceCache(services.GetRequiredService<CurrentCart>()));
    var app = builder.Build();
    app.MapGet("/cart", (PriceCache prices) => prices.CartId);
    return app;
}

static async Task<string> RunAsync(WebApplication app)
{
    await using var running = app;
    await app.StartAsync();
    using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    using var first = await http.GetAsync("/cart");
    using var second = await http.GetAsync("/cart");
    return (first.IsSuccessStatusCode, second.IsSuccessStatusCode) switch
    {
        (false, false) => "two errors",
        (true, true) => await first.Content.ReadAsStringAsync() == await second.Content.ReadAsStringAsync() ? "same id" : "two ids",
        (false, true) => "error, then an id",
        _ => "id, then an error",
    };
}

static string StartOriginal()
{
    var builder = CreateBuilder("Development");
    builder.Services.AddScoped<CurrentCart>();
    builder.Services.AddSingleton<PriceCache>();
    try
    {
        using var app = (IDisposable)builder.Build();
        return "starts";
    }
    catch (AggregateException)
    {
        return "doesn't start";
    }
}

static WebApplicationBuilder CreateBuilder(string environment)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    return builder;
}

// --- snippet types ---
public class CurrentCart
{
    public Guid Id { get; } = Guid.NewGuid();
}

public class PriceCache(CurrentCart cart)
{
    public Guid CartId => cart.Id;
}
