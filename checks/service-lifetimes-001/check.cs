#:sdk Microsoft.NET.Sdk.Web

// Check for service-lifetimes-001 (marked answer: a).
// Registers the question's types as its comment says, in a Production WebApplication, and measures the
// managed heap after full collections that also run pending finalizers:
// - after 200 runs of the ReportJob singleton, resolved from the container as registered;
// - after 200 resolutions of a non-disposable transient of the same size from the root provider;
// - after 200 ReportBuilders resolved from a scope that is disposed each time;
// - after the app, and with it the root provider, is gone.
// It decides each option's claim from those numbers and passes only if exactly one holds and it is the marked one:
// a: the reports stay alive while the root provider lives, a scope releases them, and they go with the provider.
// b: waiting for finalizers frees the reports.  c: resolving a transient grows memory even when it isn't disposable.
// d: Build hands out the stream's own buffer, so two Build calls on one builder return the same array.

using System.Runtime.CompilerServices;

const string marked = "a";
const int runs = 200;
const long reportBytes = 100_000;
const long small = reportBytes / 10;

var baseline = Heap();
var (jobRetained, plainRetained, scopedRetained) = await MeasureWithProvider();
var afterProvider = Heap() - baseline;

var perRun = jobRetained / runs;
var sharesBuffer = BuildSharesBuffer();
var claims = new Dictionary<string, bool>
{
    ["a"] = perRun >= reportBytes * 9 / 10 && scopedRetained / runs < small && afterProvider / runs < small,
    ["b"] = perRun < small,
    ["c"] = plainRetained / runs >= 1_000,
    ["d"] = sharesBuffer,
};
var observed = $"{perRun} bytes kept per job run; {plainRetained / runs} per non-disposable resolve; " +
               $"{scopedRetained / runs} per scoped resolve; {afterProvider / runs} per run once the provider was gone; Build returns the same array twice: {sharesBuffer}";
var matching = claims.Where(c => c.Value).Select(c => c.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL service-lifetimes-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS service-lifetimes-001: {observed}; only option {marked} matches");
return 0;

static async Task<(long Job, long Plain, long Scoped)> MeasureWithProvider()
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.Services.AddTransient<ReportBuilder>();
    builder.Services.AddSingleton<ReportJob>();
    builder.Services.AddTransient<PlainReport>();
    var app = builder.Build();

    // Warm up: the container compiles a resolver after the first resolutions, a one-off cost.
    for (var i = 0; i < 5; i++) app.Services.GetRequiredService<PlainReport>();
    using (var scope = app.Services.CreateScope())
    {
        for (var i = 0; i < 5; i++) scope.ServiceProvider.GetRequiredService<ReportBuilder>();
    }

    var start = Heap();
    RunJob(app.Services.GetRequiredService<ReportJob>());
    var afterJob = Heap();
    ResolvePlain(app.Services);
    var afterPlain = Heap();
    ResolveScoped(app.Services);
    var afterScoped = Heap();

    await app.DisposeAsync();
    return (afterJob - start, afterPlain - afterJob, afterScoped - afterPlain);
}

// Each helper keeps its objects in a frame of its own, so no local outlives it.
[MethodImpl(MethodImplOptions.NoInlining)]
static void RunJob(ReportJob job)
{
    for (var i = 0; i < runs; i++) job.Run();
}

[MethodImpl(MethodImplOptions.NoInlining)]
static void ResolvePlain(IServiceProvider root)
{
    for (var i = 0; i < runs; i++) root.GetRequiredService<PlainReport>();
}

[MethodImpl(MethodImplOptions.NoInlining)]
static void ResolveScoped(IServiceProvider root)
{
    for (var i = 0; i < runs; i++)
    {
        using var scope = root.CreateScope();
        using var report = scope.ServiceProvider.GetRequiredService<ReportBuilder>();
        report.AddOrders(1_000);
    }
}

static long Heap()
{
    for (var i = 0; i < 3; i++)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    return GC.GetTotalMemory(forceFullCollection: true);
}

static bool BuildSharesBuffer()
{
    using var report = new ReportBuilder();
    report.AddOrders(10);
    return ReferenceEquals(report.Build(), report.Build());
}

// A transient as big as a finished report, but not disposable.
sealed class PlainReport
{
    public byte[] Data { get; } = new byte[100_000];
}

// --- snippet types ---
// builder.Services.AddTransient<ReportBuilder>();
// builder.Services.AddSingleton<ReportJob>();
public sealed class ReportJob(IServiceProvider services)
{
    public byte[] Run() // called every minute; the caller uploads the bytes
    {
        using var report = services.GetRequiredService<ReportBuilder>();
        report.AddOrders(1_000);
        return report.Build();
    }
}

public sealed class ReportBuilder : IDisposable
{
    private readonly MemoryStream _report = new();

    public void AddOrders(int count) => _report.Write(new byte[count * 100]);
    public byte[] Build() => _report.ToArray();
    public void Dispose() => _report.Dispose();
}
