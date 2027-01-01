#:package Quartz@4.11.0
#:package Microsoft.Extensions.Hosting@10.0.16
#:package Microsoft.Extensions.TimeProvider.Testing@10.11.1
#:property PublishAot=false

// Check for quartz-004 (marked answer: d). Needs Docker.
// Runs this same program, with the question's code, in two containers of the image aspnet:10.0: one as it is, and one with
// Berlin's time zone, like the laptop. Inside, the job runs on a clock that the check moves, on a day in January and on
// one in July. Option a needs the job to run at 7:00 UTC in Berlin's zone too, option b needs the container's clock to
// differ from this machine's, and option c needs a run that was planned for an earlier time. Option d needs the zone of
// the container to be UTC, and the zone to make the difference. As a control, both fixes from the details must give
// 7:00 in Berlin in the unchanged container.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Quartz;

const string marked = "d";
const string image = "mcr.microsoft.com/dotnet/aspnet:10.0";

if (args is ["in-container"])
{
    var report = new Report(DateTimeOffset.UtcNow, await RunAsync(Question), await RunAsync(ZoneOnTrigger), await RunAsync(ZoneOnScheduler));
    Console.WriteLine(JsonSerializer.Serialize(report, JsonSerializerOptions.Web));
    return 0;
}

var before = DateTimeOffset.UtcNow;
var container = RunInContainer();
var after = DateTimeOffset.UtcNow;
var laptop = RunInContainer("-e", "TZ=Europe/Berlin");

// The run of January 5 and the one of July 5, as the staff in Berlin sees them.
var controls = laptop.Question is [{ InBerlin: "07:00" }, { InBerlin: "07:00" }] && container.Question is [{ InBerlin: "08:00" }, { InBerlin: "09:00" }]
    && container.ZoneOnTrigger.All(run => run.InBerlin == "07:00") && container.ZoneOnScheduler.All(run => run.InBerlin == "07:00");
var tolerance = TimeSpan.FromMinutes(10);
var options = new Dictionary<string, bool>
{
    ["a"] = laptop.Question.All(run => run.Started == "07:00"),
    ["b"] = container.Now < before - tolerance || container.Now > after + tolerance,
    ["c"] = container.Question.Any(run => run.Planned != run.Started || run.Misfires > 0),
    ["d"] = container.Question.All(run => run is { MachineOffset: 0, Started: "07:00" }) && laptop.Question.All(run => run.Started != "07:00"),
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();
var observed = $"Berlin time of the run in January and July: {Show(laptop.Question)} on a machine in Berlin's zone; {Show(container.Question)} in the container, "
    + $"planned for {string.Join(" and ", container.Question.Select(run => run.Planned))} UTC, with {container.Question.Sum(run => run.Misfires)} misfires; "
    + $"with InTimeZone: {Show(container.ZoneOnTrigger)}; with UseDefaultTimeZone: {Show(container.ZoneOnScheduler)}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL quartz-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS quartz-004: {observed}; only option {marked} matches");
return 0;

static string Show(Run[] runs) => string.Join(" and ", runs.Select(run => run.InBerlin));

// The folder of this running check holds check.dll with everything it needs, so the container gets it as /app.
static Report RunInContainer(params string[] options)
{
    var start = new ProcessStartInfo("docker",
        ["run", "--rm", .. options, "--mount", $"type=bind,source={AppContext.BaseDirectory},target=/app,readonly", image, "dotnet", "/app/check.dll", "in-container"])
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    using var process = Process.Start(start)!;
    var errors = process.StandardError.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return process.ExitCode == 0
        ? JsonSerializer.Deserialize<Report>(output, JsonSerializerOptions.Web)!
        : throw new InvalidOperationException($"docker run: {output}{errors.Result}");
}

static void Question(HostApplicationBuilder builder)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
builder.AddQuartz(q => q.ScheduleJob<SendDigest>(trigger => trigger
    .WithIdentity("send-digest")
    .WithCronSchedule("0 0 7 * * ?"))); // every day at 7:00
builder.AddQuartzHostedService();
// --- end snippet statements ---
#pragma warning restore format
}

static void ZoneOnTrigger(HostApplicationBuilder builder)
{
    builder.AddQuartz(q => q.ScheduleJob<SendDigest>(trigger => trigger
        .WithIdentity("send-digest")
        .WithCronSchedule("0 0 7 * * ?", cron => cron.InTimeZone(TimeZones.FindById("Europe/Berlin")))));
    builder.AddQuartzHostedService();
}

static void ZoneOnScheduler(HostApplicationBuilder builder)
{
    builder.AddQuartz(q => q.UseDefaultTimeZone(TimeZones.FindById("Europe/Berlin")));
    Question(builder);
}

// Lets the job run once on January 5 and once on July 5.
static async Task<Run[]> RunAsync(Action<HostApplicationBuilder> register)
{
    var runs = new List<Run>();
    foreach (var month in new[] { 1, 7 })
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, month, 5, 0, 0, 0, TimeSpan.Zero));
        var digest = new Digest();
        var misfires = new MisfireCounter();
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(digest);
        builder.AddQuartz(q => q.UseTimeProvider(clock));
        register(builder);

        using var host = builder.Build();
        await host.StartAsync();
        var scheduler = await host.Services.GetRequiredService<ISchedulerFactory>().GetScheduler();
        scheduler.ListenerManager.AddTriggerListener(misfires);
        var deadline = Environment.TickCount64 + 30_000;
        while (await scheduler.GetStatus() != SchedulerStatus.Running)
        {
            if (Environment.TickCount64 > deadline) throw new TimeoutException("The scheduler didn't start within 30 seconds.");
            await Task.Delay(20);
        }

        var next = (await scheduler.GetTrigger(new TriggerKey("send-digest")))!.NextFireTimeUtc!.Value;
        clock.Advance(next - clock.GetUtcNow());
        var (planned, started) = await digest.Sent.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await host.StopAsync();

        var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        runs.Add(new Run(TimeZoneInfo.Local.GetUtcOffset(started).TotalHours, Time(planned), Time(started), Time(TimeZoneInfo.ConvertTime(started, berlin)), misfires.Count));
    }

    return [.. runs];
}

static string Time(DateTimeOffset time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

/// <summary>One run: the machine's offset from UTC in hours, the planned and the actual start in UTC, and the start in Berlin.</summary>
sealed record Run(double MachineOffset, string Planned, string Started, string InBerlin, int Misfires);

/// <summary>What a container prints: its clock, and the runs with the question's code and with each fix.</summary>
sealed record Report(DateTimeOffset Now, Run[] Question, Run[] ZoneOnTrigger, Run[] ZoneOnScheduler);

public sealed class Digest
{
    public TaskCompletionSource<(DateTimeOffset Planned, DateTimeOffset Started)> Sent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

public sealed class SendDigest(Digest digest) : IJob
{
    public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        digest.Sent.SetResult((context.ScheduledFireTimeUtc!.Value, context.FireTimeUtc));
        return ValueTask.CompletedTask;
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
