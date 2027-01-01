#:package Quartz@4.11.0
#:package Npgsql@10.0.4
#:package Microsoft.Extensions.Hosting@10.0.16
#:package Microsoft.Extensions.TimeProvider.Testing@10.11.1
#:property PublishAot=false

// Check for quartz-001 (marked answer: a).
// Runs the question's job on a clock that the check moves: the run of 09:00 takes until 09:08. An option matches if no
// order is saved twice with it. A probe job at 09:05:01 shows that the scheduler has dealt with 09:05, so its trigger
// then says whether a second run was started. Option b also needs both runs to use the one registered object, or it
// would prove nothing, and option d uses a clustered store in PostgreSQL. As a control, the overlap policy Skip from
// the details must leave out the run of 09:05.

using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Quartz;

const string marked = "a";

var question = await RunAsync(Question);
var attribute = await RunAsync(builder =>
{
    builder.AddQuartz(q => q.ScheduleJob<ImportOrdersOneByOne>(trigger => trigger
        .WithIdentity("import-orders").WithCronSchedule("0 0/5 * * * ?")));
    builder.AddQuartzHostedService();
});
var singleton = await RunAsync(builder =>
{
    builder.Services.AddSingleton<ImportOrders>();
    Question(builder);
});
var doNothing = await RunAsync(builder =>
{
    builder.AddQuartz(q => q.ScheduleJob<ImportOrders>(trigger => trigger
        .WithIdentity("import-orders")
        .WithCronSchedule("0 0/5 * * * ?", cron => cron.WithMisfireInstruction(CronTriggerMisfireInstruction.DoNothing))));
    builder.AddQuartzHostedService();
});
var clustered = await RunAsync(builder =>
{
    builder.AddQuartz(q => q.UsePersistentStore(store =>
    {
        store.UsePostgres(Environment.GetEnvironmentVariable("QUIZTIME_PG") ?? throw new InvalidOperationException("QUIZTIME_PG is not set."));
        store.UseClustering();
        store.ProvisionSchema();
    }));
    Question(builder);
});
var skip = await RunAsync(builder =>
{
    builder.AddQuartz(q => q.ScheduleJob<ImportOrders>(trigger => trigger
        .WithIdentity("import-orders").WithCronSchedule("0 0/5 * * * ?").WithOverlapPolicy(OverlapPolicy.Skip)));
    builder.AddQuartzHostedService();
}, expectedRuns: 1);

var controls = question is { SavedTwice: 3, MostAtOnce: 2, Objects: 2 } && singleton.Objects == 1 && clustered.Clustered
    && attribute.Runs == "09:00, 09:08" && skip is { SavedTwice: 0, Runs: "09:00" };
var observed = $"question: {question}; a: {attribute}; b: {singleton}; c: {doNothing}; d: {clustered}; with the overlap policy Skip: {skip}";
var options = new Dictionary<string, bool>
{
    ["a"] = attribute.SavedTwice == 0,
    ["b"] = singleton.SavedTwice == 0,
    ["c"] = doNothing.SavedTwice == 0,
    ["d"] = clustered.SavedTwice == 0,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL quartz-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS quartz-001: {observed}; only option {marked} matches");
return 0;

static void Question(HostApplicationBuilder builder)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
builder.AddQuartz(q => q.ScheduleJob<ImportOrders>(trigger => trigger
    .WithIdentity("import-orders")
    .WithCronSchedule("0 0/5 * * * ?"))); // every 5 minutes
builder.AddQuartzHostedService();
// --- end snippet statements ---
#pragma warning restore format
}

static async Task<Outcome> RunAsync(Action<HostApplicationBuilder> register, int expectedRuns = 2)
{
    var clock = new FakeTimeProvider(new DateTimeOffset(2027, 3, 1, 8, 59, 0, TimeSpan.Zero));
    var shop = new Shop(clock);
    var builder = Host.CreateApplicationBuilder();
    builder.Logging.ClearProviders();
    builder.Services.AddSingleton(shop).AddSingleton<IOrderFeed>(shop).AddSingleton<IOrderStore>(shop);
    builder.AddQuartz(q =>
    {
        q.UseTimeProvider(clock);
        q.UseDefaultTimeZone(TimeZoneInfo.Utc);
        q.AddJobListener<ObjectCounter>();
        q.ScheduleJob<Probe>(trigger => trigger.WithIdentity("probe").WithCronSchedule("1 5 9 * * ?"));
    });
    register(builder);

    using var host = builder.Build();
    await host.StartAsync();
    var scheduler = await host.Services.GetRequiredService<ISchedulerFactory>().GetScheduler();
    await WaitUntilAsync(() => scheduler.Status == SchedulerStatus.Running);

    clock.Advance(TimeSpan.FromMinutes(1)); // 09:00
    await WaitUntilAsync(() => shop.Started.Count == 1);
    clock.Advance(TimeSpan.FromMinutes(5)); // 09:05
    clock.Advance(TimeSpan.FromSeconds(1)); // 09:05:01
    await WaitUntilAsync(() => shop.ProbeRan);
    var trigger = await scheduler.GetTrigger(new TriggerKey("import-orders"));
    var startedAtFivePast = expectedRuns == 2 && trigger!.PreviousFireTimeUtc is { Minute: 5 };
    if (startedAtFivePast) await WaitUntilAsync(() => shop.Started.Count == 2);

    clock.Advance(TimeSpan.FromMinutes(3)); // 09:08:01
    shop.EndOfSave.SetResult();
    await WaitUntilAsync(() => shop.Finished == expectedRuns);
    var clustered = (await scheduler.GetMetadata()).JobStoreClustered;
    await host.StopAsync();

    return new Outcome(string.Join(", ", shop.Started.Order()), shop.MostAtOnce, shop.Saved.GroupBy(id => id).Count(saves => saves.Count() > 1),
        shop.JobObjects.Distinct(ReferenceEqualityComparer.Instance).Count(), clustered);
}

static async Task WaitUntilAsync(Func<bool> condition)
{
    var deadline = Environment.TickCount64 + 30_000;
    while (!condition())
    {
        if (Environment.TickCount64 > deadline) throw new TimeoutException("The scheduler didn't get this far within 30 seconds.");
        await Task.Delay(20);
    }
}

sealed record Outcome(string Runs, int MostAtOnce, int SavedTwice, int Objects, bool Clustered)
{
    public override string ToString() => $"runs at {Runs}, {MostAtOnce} at once, {SavedTwice} orders saved twice";
}

public interface IOrderFeed
{
    Task<IReadOnlyList<int>> GetNewAsync(CancellationToken cancellationToken);
    Task MarkAsReadAsync(IReadOnlyList<int> orders, CancellationToken cancellationToken);
}

public interface IOrderStore
{
    Task SaveAsync(IReadOnlyList<int> orders, CancellationToken cancellationToken);
}

/// <summary>The feed and the store: three new orders, and a save that takes until the check lets it end.</summary>
public sealed class Shop(TimeProvider clock) : IOrderFeed, IOrderStore
{
    private readonly Lock _lock = new();
    private readonly List<int> _unread = [1, 2, 3];
    private int _running;

    public ConcurrentQueue<string> Started { get; } = [];
    public ConcurrentQueue<int> Saved { get; } = [];
    public ConcurrentQueue<object> JobObjects { get; } = [];
    public TaskCompletionSource EndOfSave { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int MostAtOnce { get; private set; }
    public int Finished { get; private set; }
    public bool ProbeRan { get; set; }

    public Task<IReadOnlyList<int>> GetNewAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            MostAtOnce = Math.Max(MostAtOnce, ++_running);
            Started.Enqueue(clock.GetUtcNow().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture));
            return Task.FromResult<IReadOnlyList<int>>([.. _unread]);
        }
    }

    public async Task SaveAsync(IReadOnlyList<int> orders, CancellationToken cancellationToken)
    {
        await EndOfSave.Task.WaitAsync(cancellationToken);
        foreach (var order in orders) Saved.Enqueue(order);
    }

    public Task MarkAsReadAsync(IReadOnlyList<int> orders, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _unread.RemoveAll(orders.Contains);
            _running--;
            Finished++;
            return Task.CompletedTask;
        }
    }
}

public sealed class Probe(Shop shop) : IJob
{
    public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        shop.ProbeRan = true;
        return ValueTask.CompletedTask;
    }
}

public sealed class ObjectCounter(Shop shop) : IJobListener
{
    public string Name => "object-counter";

    public ValueTask JobToBeExecuted(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        if (context.JobInstance is ImportOrders) shop.JobObjects.Enqueue(context.JobInstance);
        return ValueTask.CompletedTask;
    }
}

/// <summary>Option a: the question's job, with the attribute.</summary>
[DisallowConcurrentExecution]
public sealed class ImportOrdersOneByOne(IOrderFeed feed, IOrderStore store) : IJob
{
    public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default) =>
        new ImportOrders(feed, store).Execute(context, cancellationToken);
}

// --- snippet types ---
public sealed class ImportOrders(IOrderFeed feed, IOrderStore store) : IJob
{
    public async ValueTask Execute(
        IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        var orders = await feed.GetNewAsync(cancellationToken);
        await store.SaveAsync(orders, cancellationToken);
        await feed.MarkAsReadAsync(orders, cancellationToken);
    }
}
