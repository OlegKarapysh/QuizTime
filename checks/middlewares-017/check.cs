#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for middlewares-017 (marked answer: c).
// Runs the question's middleware unchanged on Kestrel (Production, a loopback port). /slow waits until /fast has
// finished, so the requests overlap exactly as in the stem, without depending on timing. Compares the two printed
// lines with every option. Control: the same two requests one after the other print A /slow and B /fast.

const string marked = "c";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();
app.UseMiddleware<CorrelationMiddleware>();
var slowStarted = new TaskCompletionSource();
var release = new TaskCompletionSource();
app.MapGet("/slow", async () =>
{
    slowStarted.TrySetResult();
    await release.Task.WaitAsync(TimeSpan.FromSeconds(30));
});
app.MapGet("/fast", () => Results.Ok());

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var output = new StringWriter();
var stdout = Console.Out;
Console.SetOut(output);

var slow = GetAsync("/slow", "A");
await slowStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
await GetAsync("/fast", "B");
await PrintedAsync(1);
release.SetResult();
await slow;
var overlapping = await PrintedAsync(2);

await GetAsync("/slow", "A");
await PrintedAsync(3);
await GetAsync("/fast", "B");
var sequential = (await PrintedAsync(4))[2..];
Console.SetOut(stdout);
await app.StopAsync();

var observed = $"overlapping: \"{string.Join("\", \"", overlapping)}\"; one after the other: \"{string.Join("\", \"", sequential)}\"";
var control = sequential is ["A /slow", "B /fast"];
var options = new Dictionary<string, bool>
{
    ["a"] = control && overlapping is ["B /fast", "A /slow"],
    ["b"] = control && overlapping is ["A /fast", "A /slow"],
    ["c"] = control && overlapping is ["B /fast", "B /slow"],
    ["d"] = control && overlapping is ["B /fast", " /slow"],
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL middlewares-017: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS middlewares-017: {observed}; only option {marked} matches");
return 0;

async Task GetAsync(string path, string correlationId)
{
    using var request = new HttpRequestMessage(HttpMethod.Get, path);
    request.Headers.Add("X-Correlation-Id", correlationId);
    (await client.SendAsync(request)).EnsureSuccessStatusCode();
}

// The line is written after the response went out, so wait for it rather than assume it's there.
async Task<string[]> PrintedAsync(int lines)
{
    for (var i = 0; i < 300; i++)
    {
        var printed = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
        if (printed.Length >= lines) return printed;
        await Task.Delay(100);
    }

    throw new TimeoutException($"Expected {lines} lines.");
}

// --- snippet types ---
public sealed class CorrelationMiddleware(RequestDelegate next)
{
    private string? _correlationId;

    public async Task InvokeAsync(HttpContext context)
    {
        _correlationId = context.Request.Headers["X-Correlation-Id"];

        await next(context);

        Console.WriteLine($"{_correlationId} {context.Request.Path}");
    }
}
