#:package Microsoft.Extensions.Hosting@10.0.16
#:package Microsoft.Extensions.TimeProvider.Testing@10.0.0
#:property PublishAot=false

// Check for task-scheduling-001 (marked answer: a).
// Runs the question's service in one host and in two hosts that share the reminders and the mail provider, with clocks
// that the check moves. The first round takes so long that three ticks pass. With one host each reminder must still go
// out once, in rounds that don't overlap (c) and with one more round for the three ticks (b). With two hosts, a
// reminder must go out twice. d would need several services in one host.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

const string marked = "a";

var one = await RunAsync(instances: 1);
var two = await RunAsync(instances: 2);

var controls = two.Sender.MostMails > 1;
var observed = $"mails for one reminder at most: {one.Sender.MostMails} with one instance, {two.Sender.MostMails} with two; "
    + $"one instance with three ticks in the first round: {one.Sender.Rounds} rounds, at most {one.Sender.AtOnce} at a time, "
    + $"{one.Services} service in 50 scopes";
var options = new Dictionary<string, bool>
{
    ["a"] = one.Sender.MostMails == 1 && two.Sender.MostMails > 1,
    ["b"] = one.Sender.Rounds > 2,
    ["c"] = one.Sender.AtOnce > 1,
    ["d"] = one.Services > 1,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL task-scheduling-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS task-scheduling-001: {observed}; only option {marked} matches");
return 0;

// Starts the instances, each a host of its own, and lets three ticks pass while the provider keeps the first round busy.
async Task<(ReminderSender Sender, int Services)> RunAsync(int instances)
{
    var sender = new ReminderSender();
    var services = new HashSet<IHostedService>();
    var hosts = new List<(IHost Host, FakeTimeProvider Time)>();
    for (var i = 0; i < instances; i++)
    {
        var time = new FakeTimeProvider();
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(sender);
        builder.Services.AddSingleton<TimeProvider>(time);
        builder.Services.AddHostedService<ReminderJob>();
        var host = builder.Build();
        await host.StartAsync();
        hosts.Add((host, time));
        for (var s = 0; i == 0 && s < 50; s++)
        {
            using var scope = host.Services.CreateScope();
            services.UnionWith(scope.ServiceProvider.GetServices<IHostedService>());
        }
    }

    await Task.Delay(300);
    foreach (var (_, time) in hosts) time.Advance(TimeSpan.FromMinutes(10));
    await Task.Delay(500);
    foreach (var (_, time) in hosts) time.Advance(TimeSpan.FromMinutes(30));
    await Task.Delay(500);
    sender.Provider.SetResult();
    await Task.Delay(500);

    foreach (var (host, _) in hosts)
    {
        await host.StopAsync();
        host.Dispose();
    }

    return (sender, services.Count);
}

// Stands in for the reminders in the database and for the mail provider, which all instances share.
class ReminderSender
{
    private readonly Lock _lock = new();
    private readonly int[] _mails = new int[3];
    private readonly bool[] _sent = new bool[3];
    private int _running;

    public int MostMails => _mails.Max();
    public int Rounds { get; private set; }
    public int AtOnce { get; private set; }

    // The provider answers only when this is completed.
    public TaskCompletionSource Provider { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task SendDueAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            Rounds++;
            AtOnce = Math.Max(AtOnce, ++_running);
        }

        for (var i = 0; i < _sent.Length; i++)
        {
            lock (_lock)
            {
                if (_sent[i]) continue;
            }

            await Provider.Task.WaitAsync(cancellationToken);
            lock (_lock)
            {
                _mails[i]++;
                _sent[i] = true;
            }
        }

        lock (_lock) _running--;
    }
}

// --- snippet types ---
class ReminderJob(ReminderSender sender, TimeProvider time) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            // Sends each reminder that is due and then marks it as sent.
            await sender.SendDueAsync(stoppingToken);
        }
    }
}
