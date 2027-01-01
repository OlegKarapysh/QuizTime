#:package Quartz@4.11.0
#:package Npgsql@10.0.4
#:package Microsoft.Extensions.Hosting@10.0.16
#:package Microsoft.Extensions.TimeProvider.Testing@10.11.1
#:property PublishAot=false

// Check for quartz-002 (marked answer: c).
// Runs the question's code against a store in PostgreSQL, on a clock that the check moves: the first scheduler stops at
// 01:30, and a second one with the same store starts at 06:20. An option matches if it names the times of the runs that
// follow up to 07:30. As controls, the misfire instructions named in the details must give the outcomes of options a
// and b, and a trigger that AddQuartz declares must lose its missed runs unless ExistingTriggers is Keep.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Quartz;

const string marked = "c";

var claims = new Dictionary<string, string>
{
    ["a"] = "06:20, 06:20, 06:20, 06:20, 06:20, 07:00",
    ["b"] = "07:00",
    ["c"] = "06:20, 07:00",
    ["d"] = "06:20, 07:20",
};

var question = await RunAsync("question", QuestionAsync);
var ignoreMisfires = await RunAsync("ignore-misfires", scheduler => ScheduleAsync(scheduler, CronTriggerMisfireInstruction.IgnoreMisfires));
var doNothing = await RunAsync("do-nothing", scheduler => ScheduleAsync(scheduler, CronTriggerMisfireInstruction.DoNothing));
var declared = await RunAsync("declared", _ => Task.CompletedTask, Declare);
var declaredAndKept = await RunAsync("declared-and-kept", _ => Task.CompletedTask, q =>
{
    Declare(q);
    q.Services.Configure<QuartzOptions>(options => options.Scheduling.ExistingTriggers = ExistingTriggerHandling.Keep);
});

var controls = question.Before == "01:00" && ignoreMisfires.After == claims["a"] && doNothing.After == claims["b"]
    && declared.After == "07:00" && declaredAndKept.After == "06:20, 07:00";
var matching = claims.Where(claim => controls && question.After == claim.Value).Select(claim => claim.Key).ToArray();
var observed = $"runs before the stop at 01:30: {question.Before}; after the start at 06:20: {question.After}; with IgnoreMisfires: {ignoreMisfires.After}; "
    + $"with DoNothing: {doNothing.After}; declared in AddQuartz: {declared.After}, and with ExistingTriggers = Keep: {declaredAndKept.After}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL quartz-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS quartz-002: {observed}; only option {marked} matches");
return 0;

static async Task QuestionAsync(IScheduler scheduler)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var job = JobBuilder.Create<ImportOrders>()
    .WithIdentity("import-orders")
    .Build();
var trigger = TriggerBuilder.Create()
    .WithIdentity("import-orders")
    .WithCronSchedule("0 0 * * * ?") // every hour, on the hour
    .Build();
await scheduler.ScheduleJob(job, trigger);
// --- end snippet statements ---
#pragma warning restore format
}

static async Task ScheduleAsync(IScheduler scheduler, CronTriggerMisfireInstruction instruction) =>
    await scheduler.ScheduleJob(
        JobBuilder.Create<ImportOrders>().WithIdentity("import-orders").Build(),
        TriggerBuilder.Create().WithIdentity("import-orders").WithCronSchedule("0 0 * * * ?", cron => cron.WithMisfireInstruction(instruction)).Build());

static void Declare(IQuartzBuilder q) =>
    q.ScheduleJob<ImportOrders>(trigger => trigger.WithIdentity("import-orders").WithCronSchedule("0 0 * * * ?"));

static async Task<(string Before, string After)> RunAsync(string name, Func<IScheduler, Task> scheduleAsync, Action<IQuartzBuilder>? configure = null)
{
    var clock = TriggerBuilder.Clock = new FakeTimeProvider(new DateTimeOffset(2027, 3, 1, 0, 30, 0, TimeSpan.Zero));
    var before = new Runs();
    await WithSchedulerAsync(name, before, configure, async scheduler =>
    {
        await scheduleAsync(scheduler);
        clock.Advance(TimeSpan.FromMinutes(30)); // 01:00
        await WaitUntilAsync(() => ValueTask.FromResult(before.Count == 1));
        clock.Advance(TimeSpan.FromMinutes(30)); // 01:30
    });

    clock.Advance(new TimeSpan(4, 50, 0)); // 06:20
    var after = new Runs();
    await WithSchedulerAsync(name, after, configure, async scheduler =>
    {
        // Every hour that was missed is dealt with as soon as the trigger's next time isn't in the past any more.
        await WaitUntilAsync(async () => (await scheduler.GetTrigger(new TriggerKey("import-orders")))!.NextFireTimeUtc > clock.GetUtcNow());
        // Go on to 07:30, and stop at each time that the trigger plans on the way.
        var end = new DateTimeOffset(2027, 3, 1, 7, 30, 0, TimeSpan.Zero);
        while ((await scheduler.GetTrigger(new TriggerKey("import-orders")))!.NextFireTimeUtc is { } next && next <= end)
        {
            clock.Advance(next - clock.GetUtcNow());
            await WaitUntilAsync(async () => (await scheduler.GetTrigger(new TriggerKey("import-orders")))!.NextFireTimeUtc > next);
        }
    });
    return (before.ToString(), after.ToString());
}

static async Task WithSchedulerAsync(string name, Runs runs, Action<IQuartzBuilder>? configure, Func<IScheduler, Task> actAsync)
{
    var builder = Host.CreateApplicationBuilder();
    builder.Logging.ClearProviders();
    builder.Services.AddSingleton(runs);
    builder.AddQuartz(q =>
    {
        q.UseTimeProvider(TriggerBuilder.Clock);
        q.UseDefaultTimeZone(TimeZoneInfo.Utc);
        q.ConfigureScheduler(options => options.InstanceName = name);
        q.UsePersistentStore(store =>
        {
            store.UsePostgres(Environment.GetEnvironmentVariable("QUIZTIME_PG") ?? throw new InvalidOperationException("QUIZTIME_PG is not set."));
            store.ProvisionSchema();
        });
        configure?.Invoke(q);
    });
    // The host's stop waits for the jobs that have started, so the runs are complete after it.
    builder.AddQuartzHostedService(options => options.WaitForJobsToComplete = true);

    using var host = builder.Build();
    await host.StartAsync();
    var scheduler = await host.Services.GetRequiredService<ISchedulerFactory>().GetScheduler();
    await WaitUntilAsync(async () => await scheduler.GetStatus() == SchedulerStatus.Running);
    await actAsync(scheduler);
    await host.StopAsync();
}

static async Task WaitUntilAsync(Func<ValueTask<bool>> condition)
{
    var deadline = Environment.TickCount64 + 30_000;
    while (!await condition())
    {
        if (Environment.TickCount64 > deadline) throw new TimeoutException("The scheduler didn't get this far within 30 seconds.");
        await Task.Delay(20);
    }
}

/// <summary>Gives the question's TriggerBuilder.Create() the check's clock, as AddQuartz does for the triggers it declares.</summary>
static class TriggerBuilder
{
    public static FakeTimeProvider Clock { get; set; } = new();

    public static TriggerBuilder<IJob> Create() => Quartz.TriggerBuilder.Create(Clock);
}

/// <summary>The times at which Quartz fired the trigger, by the check's clock.</summary>
public sealed class Runs
{
    private readonly Lock _lock = new();
    private readonly List<string> _times = [];

    public int Count { get { lock (_lock) return _times.Count; } }

    public void Add(DateTimeOffset time)
    {
        lock (_lock) _times.Add(time.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture));
    }

    public override string ToString()
    {
        lock (_lock) return string.Join(", ", _times.Order(StringComparer.Ordinal));
    }
}

public sealed class ImportOrders(Runs runs) : IJob
{
    public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        runs.Add(context.FireTimeUtc);
        return ValueTask.CompletedTask;
    }
}
