#:sdk Microsoft.NET.Sdk.Web
#:package Hangfire.AspNetCore@1.8.25
#:package Hangfire.PostgreSql@1.21.1
#:package Newtonsoft.Json@13.0.4
#:property PublishAot=false

// Check for hangfire-005 (marked answer: c).
// Starts the question's job and deletes it with the request that the dashboard's button sends. The job has three pages and
// waits in the second one until its token is canceled or the check lets it go on. Options a and b need the run to reach the
// last page, a with a token that can't be canceled. c needs it to stop without a second run, and d to stop and run again.
// The worker removes a job from the queue after it has handled the run's end, so the check looks for a retry after that.
// Controls: a job without a token parameter is deleted at the same time and must go on to the last page, a job that throws
// a cancellation of its own must be retried, and a job that runs when the server stops must start again on the next server.

using System.Threading.Channels;
using Hangfire;
using Hangfire.PostgreSql;
using Hangfire.States;
using Npgsql;

const string marked = "c";
var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG") ?? throw new InvalidOperationException("Set QUIZTIME_PG.");
var interval = new BackgroundJobServerOptions().CancellationCheckInterval;

// Hangfire keeps its default of 10 attempts; only the delays between them are cut to zero.
GlobalJobFilters.Filters.Select(filter => filter.Instance).OfType<AutomaticRetryAttribute>().Single().DelaysInSeconds = [0];

await using var first = await StartAppAsync();
var jobs = first.Services.GetRequiredService<IBackgroundJobClient>();
var exports = new PriceExports(jobs);

var deletedId = exports.Start();
var question = await NextRunAsync();
var withoutTokenId = jobs.Enqueue<JobWithoutToken>(job => job.RunAsync());
var withoutToken = await NextRunAsync();
await Task.WhenAll(question.AtPageTwo.Task, withoutToken.AtPageTwo.Task).WaitAsync(TimeSpan.FromSeconds(30));

using var http = new HttpClient { BaseAddress = new Uri(first.Urls.Single()) };
using var form = new FormUrlEncodedContent([new("jobs[]", deletedId), new("jobs[]", withoutTokenId)]);
using var response = await http.PostAsync("/hangfire/jobs/processing/delete", form);
response.EnsureSuccessStatusCode();

await Task.WhenAny(question.Ended.Task, Task.Delay(TimeSpan.FromSeconds(30)));
question.GoOn.TrySetResult();
withoutToken.GoOn.TrySetResult();
await Task.WhenAll(question.Ended.Task, withoutToken.Ended.Task).WaitAsync(TimeSpan.FromSeconds(30));
var deletedStates = await FinalStatesAsync(deletedId);
var withoutTokenStates = await FinalStatesAsync(withoutTokenId);

var ownCancellationId = jobs.Enqueue<JobWithTimeout>(job => job.RunAsync(CancellationToken.None));
await NextRunAsync();
await (await NextRunAsync()).Ended.Task.WaitAsync(TimeSpan.FromSeconds(30));
var ownCancellationStates = await FinalStatesAsync(ownCancellationId);

var stoppedId = exports.Start();
var beforeStop = await NextRunAsync();
await beforeStop.AtPageTwo.Task.WaitAsync(TimeSpan.FromSeconds(30));
await first.StopAsync();
await using var second = await StartAppAsync();
var afterStop = await NextRunAsync();
afterStop.GoOn.TrySetResult();
await afterStop.Ended.Task.WaitAsync(TimeSpan.FromSeconds(30));
var stoppedStates = await FinalStatesAsync(stoppedId);
await second.StopAsync();

var controls = interval == TimeSpan.FromSeconds(5)
    && withoutToken.Pages is [1, 2, 3] && withoutTokenStates is ["Enqueued", "Processing", "Deleted"]
    && ownCancellationStates is ["Enqueued", "Processing", "Failed", .., "Processing", "Succeeded"]
    && beforeStop.Pages is [1, 2] && afterStop.Pages is [1, 2, 3] && stoppedStates is ["Enqueued", "Processing", "Processing", "Succeeded"];
var finished = question.Pages is [1, 2, 3];
var ranAgain = deletedStates.Count(state => state == ProcessingState.StateName) > 1 || deletedStates[^1] != DeletedState.StateName;
var matching = new Dictionary<string, bool>
{
    ["a"] = finished && !question.Token.CanBeCanceled,
    ["b"] = finished && question.Token.CanBeCanceled,
    ["c"] = !finished && !ranAgain && question.Token.IsCancellationRequested,
    ["d"] = !finished && ranAgain,
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"deleted run: pages {Show(question.Pages)}, token can be canceled: {question.Token.CanBeCanceled}, states {Show(deletedStates)}; "
    + $"without a token parameter: pages {Show(withoutToken.Pages)}, states {Show(withoutTokenStates)}; "
    + $"own cancellation: states {Show(ownCancellationStates)}; "
    + $"server stopped: pages {Show(beforeStop.Pages)}, then {Show(afterStop.Pages)}, states {Show(stoppedStates)}; "
    + $"state read every {interval.TotalSeconds} s";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL hangfire-005: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS hangfire-005: {observed}; only option {marked} matches");
return 0;

async Task<WebApplication> StartAppAsync()
{
    var builder = WebApplication.CreateBuilder();
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddScoped<Run>();
    builder.Services.AddScoped<IPriceList, ThreePages>();
    builder.Services.AddScoped<IPartner, WaitingPartner>();
    builder.Services.AddHangfire(c => c.UseSimpleAssemblyNameTypeSerializer().UseRecommendedSerializerSettings()
        .UsePostgreSqlStorage(o => o.UseNpgsqlConnection(connectionString), new PostgreSqlStorageOptions { QueuePollInterval = TimeSpan.FromMilliseconds(100) }));
    builder.Services.AddHangfireServer(o => o.WorkerCount = 2);
    var app = builder.Build();
    app.MapHangfireDashboard();
    await app.StartAsync();
    return app;
}

static async Task<Run> NextRunAsync() => await Run.Started.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30));

static string Show<T>(IEnumerable<T> values) => $"[{string.Join(", ", values)}]";

// The states of the job, oldest first, once no worker has it and it isn't waiting for one.
async Task<string[]> FinalStatesAsync(string jobId)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    await using var connection = new NpgsqlConnection(connectionString);
    await connection.OpenAsync(timeout.Token);
    while (true)
    {
        await using (var queued = new NpgsqlCommand("SELECT count(*) FROM hangfire.jobqueue WHERE jobid = $1", connection))
        {
            queued.Parameters.Add(new() { Value = long.Parse(jobId) });
            if ((long)(await queued.ExecuteScalarAsync(timeout.Token))! == 0)
            {
                await using var states = new NpgsqlCommand("SELECT array_agg(name ORDER BY id) FROM hangfire.state WHERE jobid = $1", connection);
                states.Parameters.Add(new() { Value = long.Parse(jobId) });
                var names = (string[])(await states.ExecuteScalarAsync(timeout.Token))!;
                if (names[^1] is "Succeeded" or "Deleted" or "Failed") return names;
            }
        }

        await Task.Delay(100, timeout.Token);
    }
}

/// <summary>What one run of a job did. Hangfire creates a scope for each run and disposes it at the end.</summary>
public sealed class Run : IDisposable
{
    public Run() => Started.Writer.TryWrite(this);

    public static Channel<Run> Started { get; } = Channel.CreateUnbounded<Run>();
    public List<int> Pages { get; } = [];
    public CancellationToken Token { get; set; }
    public TaskCompletionSource AtPageTwo { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource GoOn { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Dispose() => Ended.TrySetResult();
}

public interface IPriceList
{
    Task<int[]> GetPagesAsync(CancellationToken token);
}

public interface IPartner
{
    Task SendAsync(int page, CancellationToken token);
}

public sealed class ThreePages : IPriceList
{
    public Task<int[]> GetPagesAsync(CancellationToken token) => Task.FromResult<int[]>([1, 2, 3]);
}

public sealed class WaitingPartner(Run run) : IPartner
{
    public async Task SendAsync(int page, CancellationToken token)
    {
        run.Token = token;
        run.Pages.Add(page);
        if (page != 2) return;
        run.AtPageTwo.TrySetResult();
        await run.GoOn.Task.WaitAsync(token);
    }
}

public sealed class JobWithoutToken(IPriceList prices, IPartner partner)
{
    public async Task RunAsync()
    {
        foreach (var page in await prices.GetPagesAsync(CancellationToken.None))
        {
            await partner.SendAsync(page, CancellationToken.None);
        }
    }
}

/// <summary>The first run fails as an HttpClient does after a timeout, although nobody canceled the job.</summary>
public sealed class JobWithTimeout(Run run)
{
    private static int s_runs;

    public Task RunAsync(CancellationToken token)
    {
        run.Token = token;
        return Interlocked.Increment(ref s_runs) == 1 ? throw new TaskCanceledException("The request timed out.") : Task.CompletedTask;
    }
}

// --- snippet types ---
public class PriceExports(IBackgroundJobClient jobs)
{
    public string Start() =>
        jobs.Enqueue<PriceExportJob>(job => job.RunAsync(CancellationToken.None));
}

public class PriceExportJob(IPriceList prices, IPartner partner)
{
    public async Task RunAsync(CancellationToken token)
    {
        foreach (var page in await prices.GetPagesAsync(token))
        {
            await partner.SendAsync(page, token);
        }
    }
}
