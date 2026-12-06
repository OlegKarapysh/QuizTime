#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

using System.Diagnostics;

// Check for async-await-004 (marked answer: c).
// Hosts the question's endpoint unchanged on Kestrel (Production, a loopback port). The rates service is a second
// Kestrel app in a child process (RATES_CHILD=1, its own thread pool) that answers after a 50 ms Task.Delay, and the
// typed client keeps AddHttpClient's default primary handler, so connection pooling is real. A harness endpoint does the
// same call with await instead of .Result. The check sends the same burst (1000 requests over 200
// connections) first to the async control, then to the question's endpoint, sampling ThreadPool.ThreadCount. Each option
// predicts something different: (a) a per-server connection cap in HttpClient and (d) a Kestrel request cap would slow
// the async control too, since it uses the same RatesClient and server; (b) a deadlock on a request context would leave
// requests failing or never finishing; (c) starvation means only the blocking endpoint is slow, every request still
// succeeds, and the pool grows far past its minimum while it runs. It passes only if exactly the marked option's
// prediction holds. Starvation needs far fewer cores than concurrent requests; a runner with 200+ cores wouldn't starve.
// Exit code 0 = pass.

if (Environment.GetEnvironmentVariable("RATES_CHILD") == "1")
{
    var ratesBuilder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    ratesBuilder.Logging.ClearProviders();
    var ratesApp = ratesBuilder.Build();
    ratesApp.MapGet("/rates/{currency}", async (string currency) =>
    {
        await Task.Delay(50);
        return new Rate(1.08m);
    });
    await ratesApp.StartAsync();
    Console.WriteLine(ratesApp.Urls.First());
    await ratesApp.WaitForShutdownAsync();
    return 0;
}

var options = new Dictionary<string, Func<Run, Run, bool>>
{
    ["a"] = (control, blocking) => control.Elapsed * 3 > blocking.Elapsed,
    ["b"] = (control, blocking) => blocking.Succeeded < blocking.Sent,
    ["c"] = (control, blocking) => blocking.Succeeded == blocking.Sent && blocking.Elapsed > control.Elapsed * 5
        && blocking.MaxThreads >= control.MaxThreads + 30,
    ["d"] = (control, blocking) => control.Elapsed * 3 > blocking.Elapsed,
};
const string marked = "c";

var ratesStart = new ProcessStartInfo(Environment.ProcessPath!)
{
    RedirectStandardOutput = true,
    Environment = { ["RATES_CHILD"] = "1", ["ASPNETCORE_URLS"] = "http://127.0.0.1:0" },
};
if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet") ratesStart.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
var ratesProcess = Process.Start(ratesStart)!;
AppDomain.CurrentDomain.ProcessExit += (_, _) => StopRates();
var ratesUrl = await ratesProcess.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60))
    ?? throw new InvalidOperationException("The rates service exited before printing its address");

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddHttpClient<RatesClient>(c => c.BaseAddress = new Uri(ratesUrl.TrimEnd('/') + "/"));
var app = builder.Build();

// --- snippet statements ---
app.MapGet("/prices/{sku}", (string sku, RatesClient rates) =>
{
    decimal rate = rates.GetRateAsync("EUR").Result;
    return Results.Ok(new { sku, price = 10m * rate });
});
// --- end snippet statements ---

app.MapGet("/control/prices/{sku}", async (string sku, RatesClient rates) =>
{
    decimal rate = await rates.GetRateAsync("EUR");
    return Results.Ok(new { sku, price = 10m * rate });
});

await app.StartAsync();
var baseAddress = new Uri(app.Urls.First());
// A first burst opens the connections to the rates service; a burst of new connections can overflow the OS accept
// backlog, which says nothing about the endpoint, so this run is discarded.
await Burst("/control/prices/");
var control = await Burst("/control/prices/");
var blocking = await Burst("/prices/");
await app.StopAsync();
StopRates();

var observed = $"control {control}; blocking {blocking}; {Environment.ProcessorCount} cores";
var matching = options.Where(o => o.Value(control, blocking)).Select(o => o.Key).ToArray();
if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL async-await-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS async-await-004: {observed}; only option {marked} matches");
return 0;

void StopRates()
{
    if (!ratesProcess.HasExited) ratesProcess.Kill(entireProcessTree: true);
}

async Task<Run> Burst(string path)
{
    const int requests = 1000;
    using var client = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = 200 })
    {
        BaseAddress = baseAddress,
        Timeout = TimeSpan.FromMinutes(2),
    };
    var maxThreads = ThreadPool.ThreadCount;
    var clock = Stopwatch.StartNew();
    var sampling = new Thread(() =>
    {
        while (clock.IsRunning)
        {
            maxThreads = Math.Max(maxThreads, ThreadPool.ThreadCount);
            Thread.Sleep(20);
        }
    })
    { IsBackground = true };
    sampling.Start();

    var calls = Enumerable.Range(0, requests).Select(async i =>
    {
        // A burst of new connections can overflow the OS accept backlog; a reset connection is retried, since it says
        // nothing about the app. A timeout or an error status counts as a failed request.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var response = await client.GetAsync(path + i);
                return response.IsSuccessStatusCode;
            }
            catch (HttpRequestException) when (attempt < 5)
            {
            }
            catch (Exception)
            {
                return false;
            }
        }
    });
    var results = await Task.WhenAll(calls);
    clock.Stop();
    sampling.Join();
    return new Run(requests, results.Count(ok => ok), clock.Elapsed, maxThreads);
}

record Run(int Sent, int Succeeded, TimeSpan Elapsed, int MaxThreads)
{
    public override string ToString() => $"{Succeeded}/{Sent} ok in {Elapsed.TotalMilliseconds:0} ms, pool peaked at {MaxThreads} threads";
}

// --- snippet types ---
class RatesClient(HttpClient http)
{
    public async Task<decimal> GetRateAsync(string currency)
    {
        var rate = await http.GetFromJsonAsync<Rate>($"rates/{currency}");
        return rate!.Value;
    }
}

record Rate(decimal Value);
