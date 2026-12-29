#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for microservices-001 (marked answer: a).
// Runs the question's app while its database check fails, once unchanged and once per option, and asks both addresses.
// Kubernetes counts 200 to 399 as success. An option matches if the live address succeeds (no restart) and the ready
// address fails (no requests). While the database works, both must succeed.

using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

const string marked = "a";

var up = await ProbeAsync("question", databaseUp: true);
var question = await ProbeAsync("question", databaseUp: false);
var results = new Dictionary<string, (bool Live, bool Ready)>();
foreach (var option in new[] { "a", "b", "c", "d" }) results[option] = await ProbeAsync(option, databaseUp: false);

var controls = up == (true, true) && question == (false, false);
var observed = $"with a database {Show(up)}, without one {Show(question)}; " + string.Join("; ", results.Select(r => $"{r.Key}: {Show(r.Value)}"));
var matching = results.Where(r => controls && r.Value == (true, false)).Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL microservices-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS microservices-001: {observed}; only option {marked} matches");
return 0;

static string Show((bool Live, bool Ready) probes) =>
    $"live {(probes.Live ? "succeeds" : "fails")}, ready {(probes.Ready ? "succeeds" : "fails")}";

async Task<(bool Live, bool Ready)> ProbeAsync(string option, bool databaseUp)
{
    DatabaseCheck.Result = databaseUp ? HealthStatus.Healthy : option == "b" ? HealthStatus.Degraded : HealthStatus.Unhealthy;
    await using var app = BuildApp(option);
    await app.StartAsync();
    using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    using var live = await client.GetAsync("/healthz/live");
    using var ready = await client.GetAsync("/healthz/ready");
    return ((int)live.StatusCode is >= 200 and < 400, (int)ready.StatusCode is >= 200 and < 400);
}

WebApplication BuildApp(string option)
{
    var builder = WebApplication.CreateBuilder();
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    if (option is "question" or "b")
    {
#pragma warning disable format
// --- snippet statements ---
builder.Services.AddHealthChecks().AddCheck<DatabaseCheck>("database");
var app = builder.Build();

app.MapHealthChecks("/healthz/live");
app.MapHealthChecks("/healthz/ready");
// --- end snippet statements ---
#pragma warning restore format
        return app;
    }

    var checks = builder.Services.AddHealthChecks();
    if (option != "c") checks.AddCheck<DatabaseCheck>("database");
    var changed = builder.Build();
    var none = new HealthCheckOptions { Predicate = _ => false };
    changed.MapHealthChecks("/healthz/live", option == "a" ? none : new HealthCheckOptions());
    changed.MapHealthChecks("/healthz/ready", option == "d" ? none : new HealthCheckOptions());
    return changed;
}

class DatabaseCheck : IHealthCheck
{
    public static HealthStatus Result { get; set; }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(new HealthCheckResult(Result));
}
