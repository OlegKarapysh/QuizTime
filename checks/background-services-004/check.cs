#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for background-services-004 (marked answer: c).
// Runs the question's worker and one variant per option in a real host for five seconds. The first pass works, the
// second throws a TimeoutException, all later ones work. Records whether the API still answers and whether the worker
// made another pass after the failed one.

const string marked = "c";

var runs = await Task.WhenAll(
    RunAsync<ReservationCleanup>(),
    RunAsync<ReservationCleanup>(services => services.Configure<HostOptions>(o => o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore)),
    RunAsync<CatchAroundLoop>(),
    RunAsync<CatchInsideLoop>(),
    RunAsync<CatchAroundStart>());

var observed = $"question [{runs[0]}], a [{runs[1]}], b [{runs[2]}], c [{runs[3]}], d [{runs[4]}]";
var bug = runs[0] == "API down, worker stopped";
var options = new Dictionary<string, bool>
{
    ["a"] = bug && runs[1] == "API up, worker goes on",
    ["b"] = bug && runs[2] == "API up, worker goes on",
    ["c"] = bug && runs[3] == "API up, worker goes on",
    ["d"] = bug && runs[4] == "API up, worker goes on",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL background-services-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS background-services-004: {observed}; only option {marked} matches");
return 0;

static async Task<string> RunAsync<TWorker>(Action<IServiceCollection>? configure = null)
    where TWorker : class, IHostedService
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    var stock = new Stock();
    builder.Services.AddSingleton(stock);
    builder.Services.AddHostedService<TWorker>();
    configure?.Invoke(builder.Services);
    await using var app = builder.Build();
    app.MapGet("/", () => "up");
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    app.Lifetime.ApplicationStarted.Register(started.SetResult);
    var run = app.RunAsync();
    await started.Task;
    using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    await Task.Delay(TimeSpan.FromSeconds(5));
    var goesOn = stock.Passes > 2;
    string api;
    try
    {
        api = await http.GetStringAsync("/");
    }
    catch (HttpRequestException)
    {
        api = "down";
    }

    if (api == "up")
    {
        app.Lifetime.StopApplication();
    }

    await run;
    return $"API {api}, worker {(goesOn ? "goes on" : "stopped")}";
}

public class Stock
{
    public int Passes { get; private set; }

    public async Task ReleaseExpiredAsync(CancellationToken cancellationToken)
    {
        await Task.Yield();
        if (++Passes == 2)
        {
            throw new TimeoutException("The database is busy.");
        }
    }
}

public sealed class CatchAroundLoop(Stock stock, ILogger<CatchAroundLoop> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await stock.ReleaseExpiredAsync(stoppingToken);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The cleanup failed");
        }
    }
}

public sealed class CatchInsideLoop(Stock stock, ILogger<CatchInsideLoop> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await stock.ReleaseExpiredAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "The pass failed");
            }
        }
    }
}

public sealed class CatchAroundStart(Stock stock, ILogger<CatchAroundStart> logger) : BackgroundService
{
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await base.StartAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The start failed");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await stock.ReleaseExpiredAsync(stoppingToken);
        }
    }
}

// --- snippet types ---
public sealed class ReservationCleanup(Stock stock) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await stock.ReleaseExpiredAsync(stoppingToken);
        }
    }
}
