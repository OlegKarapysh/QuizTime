#:sdk Microsoft.NET.Sdk.Web

// Check for middlewares-009 (marked answer: c).
// Runs the question's code unchanged on Kestrel (Production, a loopback port), sends GET /visits three
// times in a row, and works out which option the third body matches (or d, if startup throws).
// As a control, the same registrations must fail at startup in Development, which shows option d is
// what scope validation would do there. Passes only if exactly one option matches and it is the marked one.

const string marked = "c";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");

// --- snippet statements ---
builder.Services.AddScoped<VisitCounter>();
var app = builder.Build();

app.UseMiddleware<CountVisitsMiddleware>();
app.MapGet("/visits", (VisitCounter counter) => $"{counter.Count}");
// --- end snippet statements ---

string production;
try
{
    await app.StartAsync();
    using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    production = "";
    for (var i = 0; i < 3; i++)
        production = await client.GetStringAsync("/visits");
    await app.StopAsync();
}
catch (InvalidOperationException)
{
    production = "startup failed";
}

var development = await DevelopmentControlAsync();

var options = new Dictionary<string, string>
{
    ["a"] = "1",
    ["b"] = "3",
    ["c"] = "0",
    ["d"] = "startup failed",
};
var matching = options.Where(o => o.Value == production).Select(o => o.Key).ToArray();
var observed = $"Production third body: {production}; Development control: {development}";

if (matching is not [marked] || development != "startup failed")
{
    Console.Error.WriteLine($"FAIL middlewares-009: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}, Development must fail at startup");
    return 1;
}

Console.WriteLine($"PASS middlewares-009: {observed}; only option {marked} matches");
return 0;

static async Task<string> DevelopmentControlAsync()
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddScoped<VisitCounter>();
    var app = builder.Build();
    app.UseMiddleware<CountVisitsMiddleware>();
    app.MapGet("/visits", (VisitCounter counter) => $"{counter.Count}");
    try
    {
        await app.StartAsync();
        await app.StopAsync();
        return "started";
    }
    catch (InvalidOperationException)
    {
        return "startup failed";
    }
}

// --- snippet types ---
class VisitCounter
{
    public int Count { get; set; }
}

class CountVisitsMiddleware(RequestDelegate next, VisitCounter counter)
{
    public async Task InvokeAsync(HttpContext context)
    {
        counter.Count++;
        await next(context);
    }
}
