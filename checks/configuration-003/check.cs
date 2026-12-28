#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for configuration-003 (marked answer: b).
// Runs the question's endpoint on Kestrel. When the first request has read the options once, the check sets the value
// to 20 and reloads the configuration, then lets the request go on. As a control, a second request must see 20 in the
// snapshot.

using Microsoft.Extensions.Options;

const string marked = "b";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Configuration["Shop:Discount"] = "10";
var pause = new Reload();
builder.Services.AddSingleton(pause);

// --- snippet statements ---
builder.Services.Configure<ShopOptions>(builder.Configuration.GetSection("Shop"));

var app = builder.Build();

app.MapGet("/discount", async (IOptions<ShopOptions> options,
    IOptionsSnapshot<ShopOptions> snapshot, IOptionsMonitor<ShopOptions> monitor, Reload reload) =>
{
    var before = Read();
    await reload.WaitAsync();
    return $"{before}, {Read()}";

    string Read() => $"{options.Value.Discount} {snapshot.Value.Discount} {monitor.CurrentValue.Discount}";
});
// --- end snippet statements ---

await app.StartAsync();
using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var request = http.GetStringAsync("/discount");
await pause.Reached;
builder.Configuration["Shop:Discount"] = "20";
((IConfigurationRoot)app.Configuration).Reload();
pause.Continue();
var body = await request;
var next = await http.GetStringAsync("/discount");
await app.StopAsync();

var observed = $"\"{body}\"; the next request \"{next}\"";
var control = next == "10 20 20, 10 20 20";
var options = new Dictionary<string, bool>
{
    ["a"] = control && body == "10 10 10, 10 20 20",
    ["b"] = control && body == "10 10 10, 10 10 20",
    ["c"] = control && body == "10 10 10, 20 20 20",
    ["d"] = control && body == "10 10 10, 10 10 10",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL configuration-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS configuration-003: {observed}; only option {marked} matches");
return 0;

public class Reload
{
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Reached => _reached.Task;

    public void Continue() => _done.TrySetResult();

    public Task WaitAsync()
    {
        _reached.TrySetResult();
        return _done.Task;
    }
}

// --- snippet types ---
public class ShopOptions
{
    public int Discount { get; set; }
}
