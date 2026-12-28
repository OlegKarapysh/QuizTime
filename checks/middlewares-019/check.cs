#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for middlewares-019 (marked answers: b, c, e).
// Builds the question's app on Kestrel (Production, a loopback port) once per option with that line in place of the
// comment, and once without any, posts an order and looks at whether the handler ran. Without a line the
// handler must run.

string[] marked = ["b", "c", "e"];

var lines = new Dictionary<string, Action<WebApplication>>
{
    ["a"] = app => app.Use(async (context, next) => { context.Response.StatusCode = 503; await next(context); }),
    ["b"] = app => app.Use((HttpContext context, RequestDelegate next) => context.Response.WriteAsync("Closed")),
    ["c"] = app => app.Run(context => context.Response.WriteAsync("We are closed for maintenance right now")),
    ["d"] = app => app.Use(async (context, next) => { await context.Response.CompleteAsync(); await next(context); }),
    ["e"] = app => app.Map("/orders", branch => branch.Run(context => context.Response.WriteAsync("Closed"))),
};

var app = CreateApp();

// --- snippet statements ---
// the line goes here

app.MapPost("/orders", (OrderStore orders) => orders.Add());
// --- end snippet statements ---

var ran = new Dictionary<string, bool> { ["none"] = await HandlerRanAsync(app) };
foreach (var (id, line) in lines)
{
    var changed = CreateApp();
    line(changed);
    changed.MapPost("/orders", (OrderStore orders) => orders.Add());
    ran[id] = await HandlerRanAsync(changed);
}

var observed = $"handler ran: {string.Join(", ", ran.Select(r => $"{r.Key} {r.Value}"))}";
var options = ran.Where(r => r.Key != "none").ToDictionary(r => r.Key, r => ran["none"] && !r.Value);
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (!matching.SequenceEqual(marked))
{
    Console.Error.WriteLine($"FAIL middlewares-019: {observed}; true options [{string.Join(", ", matching)}]; marked [{string.Join(", ", marked)}]");
    return 1;
}

Console.WriteLine($"PASS middlewares-019: {observed}; exactly the marked options [{string.Join(", ", marked)}] are true");
return 0;

static WebApplication CreateApp()
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddSingleton<OrderStore>();
    return builder.Build();
}

static async Task<bool> HandlerRanAsync(WebApplication app)
{
    await using var running = app;
    await app.StartAsync();
    using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
        await client.PostAsync("/orders", null);
    await app.StopAsync(); // waits until the request is done on the server too
    return app.Services.GetRequiredService<OrderStore>().Count > 0;
}

sealed class OrderStore
{
    public int Count;
    public void Add() => Interlocked.Increment(ref Count);
}
