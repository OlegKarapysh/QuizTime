#:sdk Microsoft.NET.Sdk.Web
#:package OpenTelemetry.Extensions.Hosting@1.21.0
#:package OpenTelemetry.Instrumentation.AspNetCore@1.21.0
#:package OpenTelemetry.Exporter.InMemory@1.21.0

// Check for distributed-tracing-002 (marked answer: a).
// Runs the question's Program.cs fragment unchanged on Kestrel (Production, a loopback port), with an
// in-memory exporter in place of the omitted one, sends POST /orders/17, and waits for the worker's
// ProcessOrder span. Observed: whether ProcessOrder is exported and whether it's a root in its own trace.
// Controls, run in the same request by a check-only middleware with a source created before the tracer
// provider was built: a span from that early source (does an early source still get a parent?), a new
// Thread started inside the request (is Activity.Current per thread?), and, after the request ended, a span
// started with the ended request span as its explicit parent (can an ended span be a parent?).
// Passes only if exactly one option matches what was observed and it is the marked one.

using System.Diagnostics;
using System.Threading.Channels;
using OpenTelemetry.Trace;

const string marked = "a";

var early = new ActivitySource("Check.Early"); // created before the tracer provider is built
var exported = new List<Activity>();
var processed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
using var signal = new ActivityListener
{
    ShouldListenTo = source => source.Name == "Shop.Orders",
    Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.None,
    ActivityStopped = activity =>
    {
        if (activity.DisplayName == "ProcessOrder") processed.TrySetResult();
    },
};
ActivitySource.AddActivityListener(signal);

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.ConfigureOpenTelemetryTracerProvider(t => t.AddSource("Check.Early").AddInMemoryExporter(exported));

// --- snippet statements ---
builder.Services.AddSingleton(Channel.CreateUnbounded<int>());
builder.Services.AddHostedService<OrderProcessor>();
builder.Services.AddOpenTelemetry().WithTracing(t => t
    .AddAspNetCoreInstrumentation()
    .AddSource("Shop.Orders")); // exporter setup omitted

var app = builder.Build();

app.MapPost("/orders/{id:int}", async (int id, Channel<int> queue) =>
{
    await queue.Writer.WriteAsync(id);
    return Results.Accepted();
});
// --- end snippet statements ---

ActivityContext requestContext = default;
Activity? seenOnNewThread = null;
app.Use(async (context, next) =>
{
    requestContext = Activity.Current?.Context ?? default;
    using (early.StartActivity("EarlySourceChild"))
    {
    }

    var thread = new Thread(() => seenOnNewThread = Activity.Current);
    thread.Start();
    thread.Join();
    await next(context);
});

await app.StartAsync();
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
    (await client.PostAsync("/orders/17", null)).EnsureSuccessStatusCode();
var workerRan = await Task.WhenAny(processed.Task, Task.Delay(TimeSpan.FromSeconds(30))) == processed.Task;

using (early.StartActivity("ChildOfEndedRequest", ActivityKind.Internal, requestContext))
{
}

await app.StopAsync(); // waits for ExecuteAsync to finish
await app.DisposeAsync(); // flushes the tracer provider

var request = exported.Single(a => a.Source.Name == "Microsoft.AspNetCore");
var process = exported.FirstOrDefault(a => a.DisplayName == "ProcessOrder");
var earlyChild = exported.Single(a => a.DisplayName == "EarlySourceChild");
var afterEnd = exported.Single(a => a.DisplayName == "ChildOfEndedRequest");

var processExported = workerRan && process is not null;
var processIsRoot = process is not null && process.ParentSpanId == default && process.TraceId != request.TraceId;
var earlySourceParented = earlyChild.ParentSpanId == request.SpanId && earlyChild.TraceId == request.TraceId;
var newThreadSeesRequest = seenOnNewThread?.SpanId == request.SpanId;
var endedParentWorks = afterEnd.ParentSpanId == request.SpanId && afterEnd.TraceId == request.TraceId;
var observed = $"ProcessOrder exported: {processExported}, root of its own trace: {processIsRoot}; "
    + $"early-source span under the request: {earlySourceParented}; new Thread sees the request span: {newThreadSeesRequest}; "
    + $"span under the ended request span: {endedParentWorks}";

var options = new Dictionary<string, bool>
{
    ["a"] = processExported && processIsRoot && newThreadSeesRequest,
    ["b"] = !earlySourceParented,
    ["c"] = !newThreadSeesRequest,
    ["d"] = !endedParentWorks,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL distributed-tracing-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS distributed-tracing-002: {observed}; only option {marked} matches");
return 0;

// --- snippet types ---
public sealed class OrderProcessor(Channel<int> queue) : BackgroundService
{
    static readonly ActivitySource Source = new("Shop.Orders");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var orderId in queue.Reader.ReadAllAsync(stoppingToken))
        {
            using var activity = Source.StartActivity("ProcessOrder");
            activity?.SetTag("order.id", orderId);
            // ... charge, reserve stock, send the confirmation ...
        }
    }
}
