#:sdk Microsoft.NET.Sdk.Web
#:package Npgsql@10.0.4

// Check for background-services-002 (marked answer: a).
// Runs the question's worker unchanged in an ASP.NET Core 10 app on Kestrel (Production, default host
// settings, a loopback port), with GET /health as the rest of the API. Its NpgsqlDataSource points at a
// loopback socket the check controls, standing in for PostgreSQL during a failover: the worker's first
// command waits on it while the check confirms /health answers, then the check closes the connection, so
// ExecuteNonQueryAsync throws NpgsqlException as it does when the server goes away. The check records
// whether the host stopped, what was logged, whether /health still answers, and how many times the worker
// connected. It passes only if exactly one option matches and it is the marked one:
// a: the failure is logged, the host stops, and /health no longer answers.
// b: the failure is logged, but the host keeps running and /health still answers.
// c: the host keeps running and the worker tries the database again.
// d: nothing about the failure is logged.

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Npgsql;

const string marked = "a";

var database = new TcpListener(IPAddress.Loopback, 0);
database.Start();
var databasePort = ((IPEndPoint)database.LocalEndpoint).Port;

var logs = new ConcurrentQueue<(LogLevel Level, string Event, Exception? Exception)>();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.Logging.AddProvider(new RecordingLoggerProvider(logs));
builder.WebHost.UseUrls("http://127.0.0.1:0");
// No SSL or GSS negotiation, which retries on a closed connection: one open is one connection here.
var connectionString = $"Host=127.0.0.1;Port={databasePort};Username=shop;Database=shop;Pooling=false;SSL Mode=Disable;GSS Encryption Mode=Disable";

// --- snippet statements ---
builder.Services.AddSingleton(NpgsqlDataSource.Create(connectionString));
builder.Services.AddHostedService<CartCleanupWorker>();
// --- end snippet statements ---

var app = builder.Build();
app.MapGet("/health", () => "ok");

var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
app.Lifetime.ApplicationStarted.Register(() => started.TrySetResult());
var run = app.RunAsync();
await started.Task.WaitAsync(TimeSpan.FromSeconds(30));
var baseAddress = new Uri(app.Urls.First());

// The worker's first command is now connecting. Confirm the API answers, then drop the database.
var firstConnection = await database.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(30));
var healthBefore = await Health(baseAddress);
firstConnection.Client.Close();

var hostStopped = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(30))) == run;
var healthAfter = await Health(baseAddress);

var reconnects = 0;
while (database.Pending())
{
    database.AcceptTcpClient().Close();
    reconnects++;
}

database.Stop();
if (!hostStopped) await app.StopAsync();

var faultLogged = logs.Any(l => l is { Level: LogLevel.Error, Event: "BackgroundServiceFaulted", Exception: NpgsqlException });
var claims = new Dictionary<string, bool>
{
    ["a"] = healthBefore && faultLogged && hostStopped && !healthAfter,
    ["b"] = healthBefore && faultLogged && !hostStopped && healthAfter,
    ["c"] = !hostStopped && reconnects > 0,
    ["d"] = !faultLogged,
};
var observed = $"/health before the failure {(healthBefore ? "answered" : "failed")}, after it {(healthAfter ? "answered" : "failed")}; " +
               $"host stopped {hostStopped}; BackgroundServiceFaulted logged with NpgsqlException {faultLogged}; " +
               $"worker reconnected {reconnects} times; events [{string.Join(", ", logs.Where(l => l.Level >= LogLevel.Error).Select(l => $"{l.Level} {l.Event}"))}]";
var matching = claims.Where(c => c.Value).Select(c => c.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL background-services-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS background-services-002: {observed}; only option {marked} matches");
return 0;

static async Task<bool> Health(Uri baseAddress)
{
    using var client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(10) };
    try
    {
        return (await client.GetAsync("/health")).StatusCode == HttpStatusCode.OK;
    }
    catch (HttpRequestException)
    {
        return false;
    }
}

sealed class RecordingLoggerProvider(ConcurrentQueue<(LogLevel, string, Exception?)> logs) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new RecordingLogger(logs);
    public void Dispose() { }

    private sealed class RecordingLogger(ConcurrentQueue<(LogLevel, string, Exception?)> logs) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            logs.Enqueue((logLevel, eventId.Name ?? "", exception));
    }
}

// --- snippet types ---
public sealed class CartCleanupWorker(
    NpgsqlDataSource db, ILogger<CartCleanupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await using var cmd = db.CreateCommand(
                "DELETE FROM carts WHERE updated_at < now() - interval '1 day'");
            var removed = await cmd.ExecuteNonQueryAsync(stoppingToken);
            logger.LogInformation("Removed {Count} stale carts", removed);

            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }
}
