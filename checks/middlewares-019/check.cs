#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for middlewares-019 (marked answers: b, c, e).
// Builds the question's app on Kestrel (Production, a loopback port) once per option with that line in place of the
// comment, and once without any, posts an order and looks at whether the handler ran. Without a line the
// handler must run.

string[] marked = ["b", "c", "e"];

var lines = new Dictionary<string, Action<WebApplication>>
{
    ["none"] = _ => { },
    ["a"] = app => app.Use(async (context, next) => { context.Response.StatusCode = 503; await next(context); }),
    ["b"] = app => app.Use((HttpContext context, RequestDelegate next) => context.Response.WriteAsync("Closed")),
    ["c"] = app => app.Run(context => context.Response.WriteAsync("We are closed for maintenance right now")),
    ["d"] = app => app.Use(async (context, next) => { await context.Response.CompleteAsync(); await next(context); }),
    ["e"] = app => app.Map("/orders", branch => branch.Run(context => context.Response.WriteAsync("Closed"))),
};

var ran = new Dictionary<string, bool>();
foreach (var (id, line) in lines)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
    var store = new OrderStore();
    builder.Services.AddSingleton(store);

    await using var app = builder.Build();
    line(app);

// --- snippet statements ---
// the line goes here

app.MapPost("/orders", (OrderStore orders) => orders.Add());
// --- end snippet statements ---

    await app.StartAsync();
    using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
        await client.PostAsync("/orders", null);
    await app.StopAsync(); // waits until the request is done on the server too
    ran[id] = store.Count > 0;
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

sealed class OrderStore
{
    public int Count;
    public void Add() => Interlocked.Increment(ref Count);
}
