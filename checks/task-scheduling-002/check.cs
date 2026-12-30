#:package Microsoft.Extensions.Hosting@10.0.16
#:package Microsoft.Extensions.TimeProvider.Testing@10.0.0
#:property PublishAot=false

// Check for task-scheduling-002 (marked answer: c).
// Runs the question's service with a clock that the check moves day by day: first in 30 hosts that live for three
// days each, as with a deployment every three days, then in one that lives for three weeks. The first ones must never
// delete anything (b needs a run), and the last one must do it three times, with its loop still running (a and d).

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

const string marked = "c";

// 30 processes in a row that live for three days each, then one that lives for three weeks.
var deployed = 0;
for (var i = 0; i < 30; i++) deployed += (await RunAsync(days: 3)).Runs;
var (weekly, alive) = await RunAsync(days: 21);

var controls = alive;
var observed = $"30 processes that live for 3 days each delete old carts {deployed} times; one that lives for 21 days does it {weekly} times, "
    + $"and its loop still runs then: {alive}";
var options = new Dictionary<string, bool>
{
    ["a"] = weekly == 0,
    ["b"] = deployed > 0,
    ["c"] = deployed == 0 && weekly == 3,
    ["d"] = weekly == 0,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL task-scheduling-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS task-scheduling-002: {observed}; only option {marked} matches");
return 0;

// Starts the API as a new process would, lets the days pass one by one and stops it.
async Task<(int Runs, bool Alive)> RunAsync(int days)
{
    var carts = new CartStore();
    var time = new FakeTimeProvider();
    var builder = Host.CreateApplicationBuilder();
    builder.Logging.ClearProviders();
    builder.Services.AddSingleton(carts);
    builder.Services.AddSingleton<TimeProvider>(time);
    builder.Services.AddHostedService<CartCleanupJob>();
    using var host = builder.Build();
    await host.StartAsync();
    await Task.Delay(50);
    for (var day = 0; day < days; day++)
    {
        time.Advance(TimeSpan.FromDays(1));
        await Task.Delay(20);
    }

    var job = (BackgroundService)host.Services.GetRequiredService<IHostedService>();
    var alive = job.ExecuteTask is { IsCompleted: false };
    await host.StopAsync();
    return (carts.Runs, alive);
}

class CartStore
{
    public int Runs { get; private set; }

    public Task DeleteOldAsync(CancellationToken cancellationToken)
    {
        Runs++;
        return Task.CompletedTask;
    }
}

// --- snippet types ---
class CartCleanupJob(CartStore carts, TimeProvider time) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromDays(7), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await carts.DeleteOldAsync(stoppingToken);
        }
    }
}
