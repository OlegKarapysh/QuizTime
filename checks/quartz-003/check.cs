#:package Quartz@4.11.0
#:package Npgsql@10.0.4
#:package Microsoft.Extensions.Hosting@10.0.16
#:package Microsoft.Extensions.TimeProvider.Testing@10.11.1
#:property PublishAot=false

// Check for quartz-003 (marked answer: b).
// Runs the question's code on a clock that the check moves. The mail server is down at 02:00 and back at 02:01, and the
// check goes from one planned time of the trigger to the next until a run succeeds. Option a needs the same code to run
// again sooner with a store in PostgreSQL, option b needs a retry policy to make that difference, option c needs Quartz
// to report a misfire, and option d needs more than one try at 02:00. As controls, the job throws a
// JobExecutionException: a plain one must change nothing, and one with RefireImmediately must give more tries at 02:00.

using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Quartz;

const string marked = "b";
const string nextNight = "1 02:00 failed, 2 02:00 sent";

var question = await RunAsync();
var database = await RunAsync(configure: q => q.UsePersistentStore(store =>
{
    store.UsePostgres(Environment.GetEnvironmentVariable("QUIZTIME_PG") ?? throw new InvalidOperationException("QUIZTIME_PG is not set."));
    store.ProvisionSchema();
}));
var retryPolicy = await RunAsync(configure: q => q.UseDefaultRetryPolicy(RetryPolicy.Fixed(3, TimeSpan.FromMinutes(5))));
var plainJobException = await RunAsync(failure: (_, e) => new JobExecutionException(e));
var refire = await RunAsync(failure: (tries, e) => tries < 3 ? new JobExecutionException(e) { RefireImmediately = true } : e);

var controls = question is { Tries: nextNight, LoggedErrors: > 0, StateAfterFailure: TriggerState.Normal }
    && plainJobException.Tries == nextNight && refire.Tries == "1 02:00 failed, 1 02:00 failed, 1 02:00 failed, 2 02:00 sent";
var observed = $"tries: {question.Tries}; misfires: {question.Misfires}; with a database store: {database.Tries}; with a retry policy: {retryPolicy.Tries}; "
    + $"with a plain JobExecutionException: {plainJobException.Tries}; with RefireImmediately twice: {refire.Tries}";
var options = new Dictionary<string, bool>
{
    ["a"] = database.Tries != nextNight,
    ["b"] = question.Tries == nextNight && retryPolicy.Tries == "1 02:00 failed, 1 02:05 sent",
    ["c"] = question.Misfires > 0,
    ["d"] = question.Tries.Split("1 02:00").Length > 2,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL quartz-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS quartz-003: {observed}; only option {marked} matches");
return 0;

static async Task<Outcome> RunAsync(Action<IQuartzBuilder>? configure = null, Func<int, Exception, Exception>? failure = null)
{
    var clock = new FakeTimeProvider(new DateTimeOffset(2027, 3, 1, 1, 59, 0, TimeSpan.Zero));
    var mailing = new Mailing(clock, failure ?? ((_, e) => e));
    var log = new ErrorCounter();
    var builder = Host.CreateApplicationBuilder();
    builder.Logging.ClearProviders().AddProvider(log);
    builder.Services.AddSingleton<IMailing>(mailing);
    builder.AddQuartz(q =>
    {
        q.UseTimeProvider(clock);
        q.UseDefaultTimeZone(TimeZoneInfo.Utc);
        configure?.Invoke(q);
    });
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
builder.AddQuartz(q => q.ScheduleJob<SendInvoices>(trigger => trigger
    .WithIdentity("send-invoices")
    .WithCronSchedule("0 0 2 * * ?"))); // every day at 02:00
builder.AddQuartzHostedService();
// --- end snippet statements ---
#pragma warning restore format

    using var host = builder.Build();
    await host.StartAsync();
    var scheduler = await host.Services.GetRequiredService<ISchedulerFactory>().GetScheduler();
    await WaitUntilAsync(async () => await scheduler.GetStatus() == SchedulerStatus.Running);
    var misfires = new MisfireCounter();
    scheduler.ListenerManager.AddTriggerListener(misfires);

    clock.Advance(TimeSpan.FromMinutes(1)); // 02:00
    await WaitForEndOfRunAsync(tries: 1);
    var state = await scheduler.GetTriggerState(new TriggerKey("send-invoices"));

    clock.Advance(TimeSpan.FromMinutes(1)); // 02:01
    mailing.IsUp = true;
    while (!mailing.HasSent)
    {
        var tries = mailing.Tries.Count;
        var next = (await scheduler.GetTrigger(new TriggerKey("send-invoices")))!.NextFireTimeUtc!.Value;
        clock.Advance(next - clock.GetUtcNow());
        await WaitForEndOfRunAsync(tries + 1);
    }

    await host.StopAsync();
    return new Outcome(string.Join(", ", mailing.Tries), misfires.Count, log.Count, state);

    // The trigger says Executing until the store has the result of the run, and with it the next planned time.
    Task WaitForEndOfRunAsync(int tries) => WaitUntilAsync(async () =>
        mailing.Tries.Count >= tries && await scheduler.GetTriggerState(new TriggerKey("send-invoices")) != TriggerState.Executing);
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

sealed record Outcome(string Tries, int Misfires, int LoggedErrors, TriggerState StateAfterFailure);

public interface IMailing
{
    Task SendUnsentInvoicesAsync(CancellationToken cancellationToken);
}

/// <summary>Fails while the mail server is down, and notes the day and time of each try.</summary>
public sealed class Mailing(TimeProvider clock, Func<int, Exception, Exception> failure) : IMailing
{
    public ConcurrentQueue<string> Tries { get; } = [];
    public bool IsUp { get; set; }
    public bool HasSent { get; private set; }

    public Task SendUnsentInvoicesAsync(CancellationToken cancellationToken)
    {
        var time = clock.GetUtcNow().ToString("d HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        HasSent = IsUp;
        Tries.Enqueue($"{time} {(IsUp ? "sent" : "failed")}");
        return IsUp ? Task.CompletedTask : Task.FromException(failure(Tries.Count, new HttpRequestException("The mail server is down.")));
    }
}

public sealed class MisfireCounter : ITriggerListener
{
    public string Name => "misfire-counter";
    public int Count { get; private set; }

    public ValueTask TriggerMisfired(ITrigger trigger, IScheduler scheduler, CancellationToken cancellationToken = default)
    {
        Count++;
        return ValueTask.CompletedTask;
    }
}

/// <summary>Counts the log entries that hold the exception of the job.</summary>
sealed class ErrorCounter : ILoggerProvider, ILogger
{
    private int _count;

    public int Count => _count;

    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;
    public void Dispose() { }

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel) && exception?.ToString().Contains("The mail server is down.") == true) Interlocked.Increment(ref _count);
    }
}

// --- snippet types ---
public sealed class SendInvoices(IMailing mailing) : IJob
{
    public async ValueTask Execute(
        IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        await mailing.SendUnsentInvoicesAsync(cancellationToken);
    }
}
