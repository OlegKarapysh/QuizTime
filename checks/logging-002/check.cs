#:sdk Microsoft.NET.Sdk.Web
#:package OpenTelemetry.Extensions.Hosting@1.21.0

// Check for logging-002 (marked answer: d).
// Run 1: the question's Program.cs fragment unchanged on Kestrel (Production, a loopback port). The JSON
// console output is captured, and a check-only processor on the OpenTelemetry logger (in place of the omitted
// exporter) records each LogRecord's scope keys. Sends POST /orders/17 with X-Tenant: north and waits for the
// worker's "processed" line. Observed: which lines carry TenantId on each provider.
// Run 2 (control): the same OrderProcessor and pipeline, with IncludeScopes = true on the OpenTelemetry logger,
// and the host started inside a check-only scope (Deployment = blue). Observed: does OpenTelemetry then carry
// TenantId, and does the worker's "processed" line carry the scope that was active when the host started it?
// Passes only if exactly one option matches what was observed and it is the marked one.

using System.Text.Json;
using System.Threading.Channels;
using OpenTelemetry;
using OpenTelemetry.Logs;

const string marked = "d";

// --- run 1: the question's code ---
var capture = new ScopeCapture();
var console = new StringWriter();
var stdout = Console.Out;
Console.SetOut(console);

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.Configure<OpenTelemetryLoggerOptions>(o => o.AddProcessor(capture));

// --- snippet statements ---
builder.Logging.AddJsonConsole(o => o.IncludeScopes = true);
builder.Logging.AddOpenTelemetry(o => o.IncludeFormattedMessage = true); // OTLP exporter setup omitted
builder.Services.AddSingleton(Channel.CreateUnbounded<int>());
builder.Services.AddHostedService<OrderProcessor>();

var app = builder.Build();

app.Use(async (context, next) =>
{
    var tenant = context.Request.Headers["X-Tenant"].ToString();
    using (app.Logger.BeginScope(new Dictionary<string, object?> { ["TenantId"] = tenant }))
    {
        await next(context);
    }
});

app.MapPost("/orders/{id:int}", async (int id, Channel<int> queue, ILogger<Program> logger) =>
{
    logger.LogInformation("Order {OrderId} accepted", id);
    await queue.Writer.WriteAsync(id);
    return Results.Accepted();
});
// --- end snippet statements ---

await app.StartAsync();
await PostOrderAsync(app);
var processedRun1 = await capture.WaitForProcessedAsync();
await app.StopAsync();
await app.DisposeAsync(); // flushes the console logger

Console.SetOut(stdout);
var json = JsonScopes(console.ToString());

// --- run 2: control ---
var controlCapture = new ScopeCapture();
var control = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
control.Logging.ClearProviders();
control.WebHost.UseUrls("http://127.0.0.1:0");
control.Logging.AddOpenTelemetry(o =>
{
    o.IncludeScopes = true;
    o.IncludeFormattedMessage = true;
    o.AddProcessor(controlCapture);
});
control.Services.AddSingleton(Channel.CreateUnbounded<int>());
control.Services.AddHostedService<OrderProcessor>();
var controlApp = control.Build();
controlApp.Use(async (context, next) =>
{
    using (controlApp.Logger.BeginScope(new Dictionary<string, object?> { ["TenantId"] = context.Request.Headers["X-Tenant"].ToString() }))
    {
        await next(context);
    }
});
controlApp.MapPost("/orders/{id:int}", async (int id, Channel<int> queue, ILogger<Program> logger) =>
{
    logger.LogInformation("Order {OrderId} accepted", id);
    await queue.Writer.WriteAsync(id);
    return Results.Accepted();
});
using (controlApp.Logger.BeginScope(new Dictionary<string, object?> { ["Deployment"] = "blue" }))
    await controlApp.StartAsync();
await PostOrderAsync(controlApp);
var processedRun2 = await controlCapture.WaitForProcessedAsync();
await controlApp.StopAsync();
await controlApp.DisposeAsync();

if (!processedRun1 || !processedRun2)
{
    Console.Error.WriteLine($"FAIL logging-002: the worker didn't log (run 1: {processedRun1}, control: {processedRun2}); expected both");
    return 1;
}

var consoleAccepted = json.GetValueOrDefault("Order 17 accepted")?.Contains("TenantId") == true;
var consoleProcessed = json.GetValueOrDefault("Order 17 processed")?.Contains("TenantId") == true;
var otelAccepted = capture.Keys("Order 17 accepted").Contains("TenantId");
var otelProcessed = capture.Keys("Order 17 processed").Contains("TenantId");
var ctlOtelAccepted = controlCapture.Keys("Order 17 accepted").Contains("TenantId");
var ctlProcessedHasStartupScope = controlCapture.Keys("Order 17 processed").Contains("Deployment");
var observed = $"console TenantId: accepted {consoleAccepted}, processed {consoleProcessed}; OpenTelemetry TenantId: accepted {otelAccepted}, processed {otelProcessed}; "
    + $"control with IncludeScopes: accepted has TenantId {ctlOtelAccepted}, processed has the startup scope {ctlProcessedHasStartupScope}";

var options = new Dictionary<string, bool>
{
    ["a"] = !ctlProcessedHasStartupScope,
    ["b"] = !ctlOtelAccepted,
    ["c"] = !ctlProcessedHasStartupScope,
    ["d"] = consoleAccepted && !consoleProcessed && !otelAccepted && !otelProcessed && ctlOtelAccepted && ctlProcessedHasStartupScope,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL logging-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS logging-002: {observed}; only option {marked} matches");
return 0;

static async Task PostOrderAsync(WebApplication app)
{
    using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    using var request = new HttpRequestMessage(HttpMethod.Post, "/orders/17");
    request.Headers.Add("X-Tenant", "north");
    (await client.SendAsync(request)).EnsureSuccessStatusCode();
}

// Maps each JSON console line's message to the scope keys it carries.
static Dictionary<string, HashSet<string>> JsonScopes(string output)
{
    var result = new Dictionary<string, HashSet<string>>();
    var reader = new StringReader(output);
    while (reader.ReadLine() is { } line)
    {
        if (!line.StartsWith('{')) continue;
        using var doc = JsonDocument.Parse(line);
        var keys = new HashSet<string>();
        if (doc.RootElement.TryGetProperty("Scopes", out var scopes))
        {
            foreach (var scope in scopes.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.Object))
                keys.UnionWith(scope.EnumerateObject().Select(p => p.Name));
        }

        result[doc.RootElement.GetProperty("Message").GetString()!] = keys;
    }

    return result;
}

sealed class ScopeCapture : BaseProcessor<LogRecord>
{
    readonly Lock _gate = new();
    readonly Dictionary<string, HashSet<string>> _keys = [];
    readonly TaskCompletionSource _processed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override void OnEnd(LogRecord record)
    {
        var keys = new HashSet<string>();
        record.ForEachScope((scope, set) =>
        {
            foreach (var item in scope) set.Add(item.Key);
        }, keys);
        var message = record.FormattedMessage ?? "";
        lock (_gate) _keys[message] = keys;
        if (message == "Order 17 processed") _processed.TrySetResult();
    }

    public HashSet<string> Keys(string message)
    {
        lock (_gate) return _keys.GetValueOrDefault(message) ?? [];
    }

    public async Task<bool> WaitForProcessedAsync()
    {
        var timeout = Task.Delay(TimeSpan.FromSeconds(30));
        return await Task.WhenAny(_processed.Task, timeout) == _processed.Task;
    }
}

// --- snippet types ---
public sealed class OrderProcessor(Channel<int> queue, ILogger<OrderProcessor> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var orderId in queue.Reader.ReadAllAsync(stoppingToken))
        {
            logger.LogInformation("Order {OrderId} processed", orderId);
        }
    }
}
