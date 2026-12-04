#:sdk Microsoft.NET.Sdk.Web

// Check for middlewares-902 (marked answer: a).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port) and confirms the
// problem: GET /health returns Healthy and prints nothing. Then builds the pipeline with option a
// applied (the logging middleware moved first) and passes only if GET /health still returns Healthy
// and prints "Request /health".

const string marked = "a";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
app.Use(async (context, next) =>
{
    if (context.Request.Path == "/health")
    {
        await context.Response.WriteAsync("Healthy");
        return;
    }

    await next(context);
});

app.Use(async (context, next) =>
{
    Console.WriteLine($"Request {context.Request.Path}");
    await next(context);
});

app.MapGet("/orders", () => "[]");
// --- end snippet statements ---

var before = await GetHealthAsync(app, captured);
var after = await GetHealthAsync(OptionA(), captured);
Console.SetOut(stdout);

var observed = $"as written: \"{before.Body}\", printed [{before.Printed}]; with option {marked}: \"{after.Body}\", printed [{after.Printed}]";
if (before != ("Healthy", "") || after != ("Healthy", "Request /health"))
{
    Console.Error.WriteLine($"FAIL middlewares-902: {observed}; expected option {marked} to add the log line and keep the body");
    return 1;
}

Console.WriteLine($"PASS middlewares-902: {observed}");
return 0;

static async Task<(string Body, string Printed)> GetHealthAsync(WebApplication app, StringWriter captured)
{
    captured.GetStringBuilder().Clear();
    await app.StartAsync();
    string body;
    using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
        body = await client.GetStringAsync("/health");
    await app.StopAsync();
    return (body, string.Join(" | ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));
}

static WebApplication OptionA()
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    var app = builder.Build();

    app.Use(async (context, next) =>
    {
        Console.WriteLine($"Request {context.Request.Path}");
        await next(context);
    });

    app.Use(async (context, next) =>
    {
        if (context.Request.Path == "/health")
        {
            await context.Response.WriteAsync("Healthy");
            return;
        }

        await next(context);
    });

    app.MapGet("/orders", () => "[]");
    return app;
}
