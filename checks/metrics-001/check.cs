#:sdk Microsoft.NET.Sdk.Web
#:package OpenTelemetry.Extensions.Hosting@1.22.0
#:package OpenTelemetry.Instrumentation.AspNetCore@1.22.0
#:package OpenTelemetry.Exporter.InMemory@1.22.0
#:property PublishAot=false

// Check for metrics-001 (marked answer: b).
// Runs the question's fragment unchanged on Kestrel (Production, a loopback port) with an in-memory exporter, posts an
// order and flushes: the request duration must be exported and shop.orders.placed must not. Then it applies each
// option's change to the same app and looks again. An option is right if its change alone makes the metric appear.

using System.Diagnostics.Metrics;
using OpenTelemetry;
using OpenTelemetry.Metrics;

const string marked = "b";
var results = new Dictionary<string, string>();

{
    var exported = new List<MetricSnapshot>();
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.ConfigureOpenTelemetryMeterProvider(m => m.AddInMemoryExporter(exported));

// --- snippet statements ---
builder.Services.AddSingleton<OrderMetrics>();
builder.Services.AddOpenTelemetry().WithMetrics(m => m
    .AddAspNetCoreInstrumentation()); // OTLP exporter setup omitted

var app = builder.Build();

app.MapPost("/orders", (OrderMetrics metrics) =>
{
    // ... save the order ...
    metrics.Placed();
    return Results.Created();
});
// --- end snippet statements ---

    results["question"] = await PlaceOrderAsync(app, exported);
}

results["a"] = await VariantAsync(s => new OrderCounter(NewMeter(s), observable: true));
results["b"] = await VariantAsync(s => new OrderCounter(NewMeter(s)), metrics: m => m.AddMeter("Shop.Orders"));
results["c"] = await VariantAsync(_ => new OrderCounter(new Meter("Shop.Orders")));
results["d"] = await VariantAsync(s => new OrderCounter(NewMeter(s)), resolveFirst: true);

var observed = string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));
if (results["question"] != "request duration only")
{
    Console.Error.WriteLine($"FAIL metrics-001: {observed}; expected the question's app to export the request duration only");
    return 1;
}

var options = new[] { "a", "b", "c", "d" }.ToDictionary(id => id, id => results[id] == "both");
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL metrics-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS metrics-001: {observed}; only option {marked} matches");
return 0;

static Meter NewMeter(IServiceProvider services) => services.GetRequiredService<IMeterFactory>().Create("Shop.Orders");

// The question's app with one change, in the same order: the counter is made on first use, unless resolveFirst is set.
static async Task<string> VariantAsync(
    Func<IServiceProvider, OrderCounter> counter, Action<MeterProviderBuilder>? metrics = null, bool resolveFirst = false)
{
    var exported = new List<MetricSnapshot>();
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddSingleton(counter);
    builder.Services.AddOpenTelemetry().WithMetrics(m =>
    {
        m.AddAspNetCoreInstrumentation().AddInMemoryExporter(exported);
        metrics?.Invoke(m);
    });
    var app = builder.Build();
    if (resolveFirst) app.Services.GetRequiredService<OrderCounter>();
    app.MapPost("/orders", (OrderCounter orders) => orders.Placed());
    return await PlaceOrderAsync(app, exported);
}

static async Task<string> PlaceOrderAsync(WebApplication app, List<MetricSnapshot> exported)
{
    await app.StartAsync();
    using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
        (await client.PostAsync("/orders", null)).EnsureSuccessStatusCode();
    await Task.Delay(200); // the request duration is recorded just after the response is sent
    app.Services.GetRequiredService<MeterProvider>().ForceFlush();
    await app.StopAsync();
    await app.DisposeAsync();
    var names = exported.Select(m => m.Name).ToHashSet();
    return (names.Contains("http.server.request.duration"), names.Contains("shop.orders.placed")) switch
    {
        (true, true) => "both",
        (true, false) => "request duration only",
        (false, true) => "orders only",
        _ => "neither",
    };
}

sealed class OrderCounter
{
    readonly Counter<long>? _placed;
    long _total;

    public OrderCounter(Meter meter, bool observable = false)
    {
        if (observable) meter.CreateObservableCounter("shop.orders.placed", () => _total);
        else _placed = meter.CreateCounter<long>("shop.orders.placed");
    }

    public void Placed()
    {
        _total++;
        _placed?.Add(1);
    }
}

// --- snippet types ---
public sealed class OrderMetrics(IMeterFactory factory)
{
    readonly Counter<long> _placed = factory.Create("Shop.Orders")
        .CreateCounter<long>("shop.orders.placed");

    public void Placed() => _placed.Add(1);
}
