#:package Microsoft.Extensions.Hosting@10.0.16
#:property PublishAot=false

// Check for dependency-injection-001 (marked answer: b).
// Runs the question's worker in a real host for a few iterations, then each option's loop body 20 times against a root
// provider, forces garbage collections and counts the writers that are still alive. One may survive: the last one can
// still be on the stack.

using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

const string marked = "b";

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Production" });
builder.Logging.ClearProviders();

// --- snippet statements ---
builder.Services.AddTransient<ReportWriter>();
builder.Services.AddHostedService<ReportWorker>();
// --- end snippet statements ---

int created, alive;
using (var host = builder.Build())
{
    await host.StartAsync();
    await Task.Delay(TimeSpan.FromSeconds(4.5));
    (created, alive) = Survivors();
    await host.StopAsync();
}

var a = await RunAsync(services => services.AddTransient<ReportWriter>(), async services =>
{
    using var writer = services.GetRequiredService<ReportWriter>();
    await writer.WriteAsync(default);
});
var b = await RunAsync(services => services.AddTransient<ReportWriter>(), async services =>
{
    using var scope = services.CreateScope();
    var writer = scope.ServiceProvider.GetRequiredService<ReportWriter>();
    await writer.WriteAsync(default);
});
var c = await RunAsync(services => services.AddTransient(_ => new ReportWriter()), async services =>
{
    var writer = services.GetRequiredService<ReportWriter>();
    await writer.WriteAsync(default);
});
var d = await RunAsync(services => services.AddTransient<AsyncReportWriter>(), async services =>
{
    await using var writer = services.GetRequiredService<AsyncReportWriter>();
    await writer.WriteAsync(default);
});

var observed = $"writers alive: question {alive} of {created}, a {a} of 20, b {b} of 20, c {c} of 20, d {d} of 20";
var leak = created >= 4 && alive == created;
var options = new Dictionary<string, bool>
{
    ["a"] = leak && a <= 1,
    ["b"] = leak && b <= 1,
    ["c"] = leak && c <= 1,
    ["d"] = leak && d <= 1,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL dependency-injection-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS dependency-injection-001: {observed}; only option {marked} matches");
return 0;

[MethodImpl(MethodImplOptions.NoInlining)]
static async Task<int> RunAsync(Action<IServiceCollection> register, Func<IServiceProvider, Task> iteration)
{
    Writer.All.Clear();
    var services = new ServiceCollection();
    register(services);
    var root = services.BuildServiceProvider();
    for (var i = 0; i < 20; i++)
    {
        await iteration(root);
    }

    var survivors = Survivors().Alive;
    GC.KeepAlive(root);
    return survivors;
}

static (int Created, int Alive) Survivors()
{
    for (var i = 0; i < 3; i++)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    return (Writer.All.Count, Writer.All.Count(writer => writer.IsAlive));
}

public abstract class Writer
{
    public static List<WeakReference> All { get; } = [];

    private readonly byte[] _buffer = new byte[1_000_000];

    protected Writer() => All.Add(new WeakReference(this));

    public async Task WriteAsync(CancellationToken token)
    {
        await Task.Yield();
        _buffer[0]++;
    }
}

public sealed class ReportWriter : Writer, IDisposable
{
    public void Dispose()
    {
    }
}

public sealed class AsyncReportWriter : Writer, IAsyncDisposable
{
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

// --- snippet types ---
public sealed class ReportWorker(IServiceProvider services) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var writer = services.GetRequiredService<ReportWriter>();
            await writer.WriteAsync(stoppingToken);

            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }
    }
}
