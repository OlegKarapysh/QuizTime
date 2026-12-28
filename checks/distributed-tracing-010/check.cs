#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for distributed-tracing-010 (marked answer: b).
// Runs the question's endpoint and worker unchanged on Kestrel (Production, a loopback port) with a listener that
// records every activity that is started, as OpenTelemetry's would. Posts one order per option, with StartProcessing set to that
// option's body, and compares each ProcessOrder span with the request span that queued it. An option is right if the
// span is in the request's trace, directly under the request span.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;

const string marked = "b";
var bodies = new Dictionary<string, Func<OrderMessage, Activity?>>
{
    ["a"] = message => Tracing.Source.StartActivity("ProcessOrder", ActivityKind.Consumer)?.SetTag("traceparent", message.TraceParent),
    ["b"] = message => Tracing.Source.StartActivity("ProcessOrder", ActivityKind.Consumer, message.TraceParent),
    ["c"] = message => Tracing.Source.StartActivity("ProcessOrder", ActivityKind.Consumer)?.SetParentId(message.TraceParent!),
    ["d"] = message => Tracing.Source.CreateActivity("ProcessOrder", ActivityKind.Consumer, message.TraceParent),
};

var stopped = new BlockingCollection<Activity>();
ActivitySource.AddActivityListener(new ActivityListener
{
    ShouldListenTo = s => s.Name is "Microsoft.AspNetCore" or "Shop.Orders",
    Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
    ActivityStopped = stopped.Add,
});

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddSingleton(Channel.CreateUnbounded<OrderMessage>());
builder.Services.AddHostedService<OrderProcessor>();
var app = builder.Build();

// --- snippet statements ---
app.MapPost("/orders/{id:int}", async (int id, Channel<OrderMessage> queue) =>
{
    await queue.Writer.WriteAsync(new OrderMessage(id, Activity.Current?.Id));
    return Results.Accepted();
});
// --- end snippet statements ---

await app.StartAsync();
var options = new Dictionary<string, bool>();
var results = new List<string>();
using (var client = new HttpClient(new SocketsHttpHandler { ActivityHeadersPropagator = null }) { BaseAddress = new Uri(app.Urls.First()) })
{
    foreach (var (id, body) in bodies)
    {
        Tracing.Body = body;
        (await client.PostAsync("/orders/17", null)).EnsureSuccessStatusCode();
        Activity? request = null, process = null;
        while (request is null || process is null)
        {
            // A span that is never started never stops, so a missing ProcessOrder span is a result, not an error.
            if (!stopped.TryTake(out var activity, TimeSpan.FromSeconds(3))) break;
            if (activity.Source.Name == "Shop.Orders") process = activity;
            else request = activity;
        }

        if (request is null) throw new TimeoutException("The request span didn't stop in time.");
        options[id] = process is not null && process.TraceId == request.TraceId && process.ParentSpanId == request.SpanId;
        results.Add($"{id} {(process is null ? "not recorded" : process.TraceId == request.TraceId ? "same trace" : "another trace")}");
    }
}

await app.StopAsync();
var observed = $"ProcessOrder compared with its request: {string.Join(", ", results)}";
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL distributed-tracing-010: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS distributed-tracing-010: {observed}; only option {marked} matches");
return 0;

static class Tracing
{
    public static readonly ActivitySource Source = new("Shop.Orders");
    public static Func<OrderMessage, Activity?> Body = _ => null;
    public static Activity? StartProcessing(OrderMessage message) => Body(message);
}

// --- snippet types ---
public sealed record OrderMessage(int OrderId, string? TraceParent);

public sealed class OrderProcessor(Channel<OrderMessage> queue) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in queue.Reader.ReadAllAsync(stoppingToken))
        {
            using var activity = Tracing.StartProcessing(message);
            // ... charge, reserve stock, send the confirmation ...
        }
    }
}
