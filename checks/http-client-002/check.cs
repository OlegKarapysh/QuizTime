#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for http-client-002 (marked answer: a).
// Runs the question's app on Kestrel in Production, sends the four requests with the five-second pause and compares
// the numbers with every option.

const string marked = "a";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");

// --- snippet statements ---
var created = 0;

builder.Services.AddHttpClient<RatesClient>()
    .SetHandlerLifetime(TimeSpan.FromSeconds(2))
    .ConfigurePrimaryHttpMessageHandler(() => new NumberHandler(++created));
builder.Services.AddSingleton<RatesCache>();

var app = builder.Build();

app.MapGet("/cached", (RatesCache cache) => cache.Rates.GetAsync());
app.MapGet("/direct", (RatesClient rates) => rates.GetAsync());
// --- end snippet statements ---

await app.StartAsync();
using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var numbers = new List<string> { await http.GetStringAsync("/cached"), await http.GetStringAsync("/direct") };
await Task.Delay(TimeSpan.FromSeconds(5));
numbers.AddRange([await http.GetStringAsync("/cached"), await http.GetStringAsync("/direct")]);
await app.StopAsync();

var observed = string.Join(", ", numbers);
var options = new Dictionary<string, bool>
{
    ["a"] = observed == "1, 1, 1, 2",
    ["b"] = observed == "1, 1, 2, 2",
    ["c"] = observed == "1, 2, 1, 3",
    ["d"] = observed == "1, 2, 3, 4",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL http-client-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS http-client-002: {observed}; only option {marked} matches");
return 0;

class NumberHandler(int number) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage { Content = new StringContent($"{number}") });
}

// --- snippet types ---
class RatesCache(RatesClient rates)
{
    public RatesClient Rates => rates;
}

class RatesClient(HttpClient http)
{
    public Task<string> GetAsync() => http.GetStringAsync("http://rates.example/");
}
