#:sdk Microsoft.NET.Sdk.Web
#:package OpenTelemetry.Extensions.Hosting@1.21.0
#:package OpenTelemetry.Instrumentation.AspNetCore@1.21.0
#:package OpenTelemetry.Exporter.InMemory@1.21.0

// Check for distributed-tracing-003 (marked answer: d).
// Runs the question's Program.cs fragment unchanged on Kestrel (Production, a loopback port), with an
// in-memory exporter in place of the omitted one. Sends GET /quotes twice, then waits for three RefreshRates
// spans (the timer fires at once and then every second, so the last one starts after the second request).
// Observed: whether every RefreshRates span is a child of the first request's span.
// Controls, run during the second request by a check-only middleware: a span from a static source that also
// started a span in the first request (does a source remember its first parent?), and two timers created
// through TimeProvider.System, one normally and one under ExecutionContext.SuppressFlow (does the parent come
// from the captured context or from the thread?).
// Passes only if exactly one option matches what was observed and it is the marked one.

using System.Diagnostics;
using OpenTelemetry.Trace;

const string marked = "d";

var control = new ActivitySource("Check.Control");
var exported = new List<Activity>();
var refreshes = 0;
var threeRefreshes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
using var signal = new ActivityListener
{
    ShouldListenTo = source => source.Name == "Shop.Rates",
    Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.None,
    ActivityStopped = _ =>
    {
        if (Interlocked.Increment(ref refreshes) == 3) threeRefreshes.TrySetResult();
    },
};
ActivitySource.AddActivityListener(signal);

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.ConfigureOpenTelemetryTracerProvider(t => t.AddSource("Check.Control").AddInMemoryExporter(exported));

// --- snippet statements ---
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<RatesCache>();
builder.Services.AddOpenTelemetry().WithTracing(t => t
    .AddAspNetCoreInstrumentation()
    .AddSource("Shop.Rates")); // exporter setup omitted

var app = builder.Build();

app.MapGet("/quotes", (RatesCache rates) => $"EUR/USD {rates.EurUsd}");
// --- end snippet statements ---

var requestCount = 0;
var flowedSaw = new TaskCompletionSource<ActivitySpanId?>(TaskCreationOptions.RunContinuationsAsynchronously);
var suppressedSaw = new TaskCompletionSource<ActivitySpanId?>(TaskCreationOptions.RunContinuationsAsynchronously);
var controlTimers = new List<ITimer>();
app.Use(async (context, next) =>
{
    using (control.StartActivity("ControlSpan"))
    {
    }

    if (Interlocked.Increment(ref requestCount) == 2)
    {
        controlTimers.Add(TimeProvider.System.CreateTimer(_ => flowedSaw.TrySetResult(Activity.Current?.SpanId), null, TimeSpan.Zero, Timeout.InfiniteTimeSpan));
        using (ExecutionContext.SuppressFlow())
            controlTimers.Add(TimeProvider.System.CreateTimer(_ => suppressedSaw.TrySetResult(Activity.Current?.SpanId), null, TimeSpan.Zero, Timeout.InfiniteTimeSpan));
    }

    await next(context);
});

await app.StartAsync();
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
{
    await client.GetStringAsync("/quotes");
    await client.GetStringAsync("/quotes");
}

var timeout = Task.Delay(TimeSpan.FromSeconds(30));
var waited = await Task.WhenAny(Task.WhenAll(threeRefreshes.Task, flowedSaw.Task, suppressedSaw.Task), timeout) != timeout;
await app.StopAsync();
await app.DisposeAsync(); // disposes RatesCache and flushes the tracer provider
controlTimers.ForEach(t => t.Dispose());

if (!waited)
{
    Console.Error.WriteLine($"FAIL distributed-tracing-003: timed out ({refreshes} RefreshRates spans); expected 3 and both control timers");
    return 1;
}

var spans = exported.ToArray();
var requests = spans.Where(a => a.Source.Name == "Microsoft.AspNetCore").OrderBy(a => a.StartTimeUtc).ToArray();
var (first, second) = (requests[0], requests[1]);
var refreshSpans = spans.Where(a => a.DisplayName == "RefreshRates").ToArray();
var secondEnded = second.StartTimeUtc + second.Duration;
var controlInSecond = spans.Single(a => a.DisplayName == "ControlSpan" && a.TraceId == second.TraceId);

var allUnderFirst = refreshSpans.Length >= 3
    && refreshSpans.All(a => a.TraceId == first.TraceId && a.ParentSpanId == first.SpanId)
    && refreshSpans.Any(a => a.StartTimeUtc > secondEnded);
var sourceRemembersFirstParent = controlInSecond.ParentSpanId != second.SpanId;
var flowedTimerSeesRequest = flowedSaw.Task.Result == second.SpanId;
var suppressedTimerSeesRequest = suppressedSaw.Task.Result is not null;
var observed = $"{refreshSpans.Length} RefreshRates spans, all children of the first request (some after the second ended): {allUnderFirst}; "
    + $"second traces apart: {first.TraceId != second.TraceId}; control source span parented to the second request: {!sourceRemembersFirstParent}; "
    + $"timer created in the second request sees it: {flowedTimerSeesRequest}; same with SuppressFlow: {suppressedTimerSeesRequest}";

var options = new Dictionary<string, bool>
{
    ["a"] = sourceRemembersFirstParent,
    ["b"] = suppressedTimerSeesRequest,
    ["c"] = !allUnderFirst,
    ["d"] = allUnderFirst && flowedTimerSeesRequest && !suppressedTimerSeesRequest,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL distributed-tracing-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS distributed-tracing-003: {observed}; only option {marked} matches");
return 0;

// --- snippet types ---
public sealed class RatesCache : IDisposable
{
    static readonly ActivitySource Source = new("Shop.Rates");
    readonly ITimer _timer;

    public RatesCache(TimeProvider time) =>
        _timer = time.CreateTimer(_ => Refresh(), null, TimeSpan.Zero, TimeSpan.FromSeconds(1));

    public decimal EurUsd { get; private set; }

    void Refresh()
    {
        using var activity = Source.StartActivity("RefreshRates");
        EurUsd = 1.08m; // stands in for calling the rates provider
    }

    public void Dispose() => _timer.Dispose();
}
