#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for http-client-001 (marked answer: c).
// Two Kestrel servers play the supplier's old and new server. The question's own handler stays in place; the check only
// sets its connect step, which looks up "DNS" (a variable), so a pooled connection stays with the old server, as in
// production. The factory's default handler lifetime is scaled down from two minutes to two seconds (and option a's to
// one). Each variant refreshes once, the DNS record changes, the lifetimes pass, and it refreshes again. As a control,
// the same singleton with the factory's default handler follows the move, because of its PooledConnectionLifetime.

using System.Net.Sockets;

const string marked = "c";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");

var oldServer = await StartServerAsync("old");
var newServer = await StartServerAsync("new");

// --- snippet statements ---
builder.Services
    .AddHttpClient<SupplierClient>(http =>
        http.BaseAddress = new Uri("http://stock.supplier.example"))
    .ConfigurePrimaryHttpMessageHandler(() =>
        new SocketsHttpHandler { UseCookies = false });
builder.Services.AddSingleton<StockCache>();
// --- end snippet statements ---

var runs = await Task.WhenAll(
    RunAsync(builder.Services, services => services.GetRequiredService<StockCache>().RefreshAsync),
    RunAsync(Services(client => client.SetHandlerLifetime(TimeSpan.FromSeconds(1))), services => services.GetRequiredService<StockCache>().RefreshAsync),
    RunAsync(Services(), services => new ScopedStockCache(services).RefreshAsync),
    RunAsync(Services(), services => () => services.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(SupplierClient)).GetStringAsync("/stock")),
    RunAsync(Services(client => client.ConfigureHttpClient(http => http.Timeout = TimeSpan.FromSeconds(1))), services => services.GetRequiredService<StockCache>().RefreshAsync),
    RunAsync(Services(customHandler: false), services => services.GetRequiredService<StockCache>().RefreshAsync));
await oldServer.StopAsync();
await newServer.StopAsync();

var observed = $"server before and after the move: question {runs[0]}, a {runs[1]}, b {runs[2]}, c {runs[3]}, d {runs[4]}; with the default handler {runs[5]}";
var bug = runs[0] == "old/old" && runs[5] == "old/new";
var options = new Dictionary<string, bool>
{
    ["a"] = bug && runs[1] == "old/new",
    ["b"] = bug && runs[2] == "old/new",
    ["c"] = bug && runs[3] == "old/new",
    ["d"] = bug && runs[4] == "old/new",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL http-client-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS http-client-001: {observed}; only option {marked} matches");
return 0;

async Task<string> RunAsync(IServiceCollection services, Func<IServiceProvider, Func<Task<string>>> start)
{
    var port = new Uri(oldServer.Urls.First()).Port;
    services.ConfigureHttpClientDefaults(client => client.SetHandlerLifetime(TimeSpan.FromSeconds(2)));
    services.AddHttpClient(nameof(SupplierClient)).ConfigurePrimaryHttpMessageHandler((handler, _) =>
        ((SocketsHttpHandler)handler).ConnectCallback = async (_, token) =>
        {
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            await socket.ConnectAsync("127.0.0.1", port, token);
            return new NetworkStream(socket, ownsSocket: true);
        });
    await using var provider = services.BuildServiceProvider();
    var refresh = start(provider);
    var before = await refresh();
    port = new Uri(newServer.Urls.First()).Port;
    await Task.Delay(TimeSpan.FromSeconds(4));
    return $"{before}/{await refresh()}";
}

static IServiceCollection Services(Action<IHttpClientBuilder>? configure = null, bool customHandler = true)
{
    var services = new ServiceCollection();
    var client = services.AddHttpClient<SupplierClient>(http => http.BaseAddress = new Uri("http://stock.supplier.example"));
    if (customHandler)
    {
        client.ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseCookies = false });
    }

    configure?.Invoke(client);
    return services.AddSingleton<StockCache>();
}

static async Task<WebApplication> StartServerAsync(string name)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    var app = builder.Build();
    app.MapGet("/stock", () => name);
    await app.StartAsync();
    return app;
}

public sealed class ScopedStockCache(IServiceProvider services)
{
    private readonly SupplierClient _supplier = services.CreateScope().ServiceProvider.GetRequiredService<SupplierClient>();

    public Task<string> RefreshAsync() => _supplier.GetStockAsync();
}

// --- snippet types ---
public sealed class StockCache(SupplierClient supplier)
{
    public Task<string> RefreshAsync() => supplier.GetStockAsync();
}

public sealed class SupplierClient(HttpClient http)
{
    public Task<string> GetStockAsync() => http.GetStringAsync("/stock");
}
