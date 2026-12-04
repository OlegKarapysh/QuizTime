#:sdk Microsoft.NET.Sdk.Web

// Check for middlewares-901 (marked answer: c).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port), sends GET /admin/users,
// and passes only if exactly one option matches the printed lines and it is the marked one. Each option
// maps to the exact lines it claims; "nothing else" means no further line.

var options = new Dictionary<string, string>
{
    ["a"] = "Admin /users",
    ["b"] = "Admin /admin/users",
    ["c"] = "Admin /users, Main /admin/users",
    ["d"] = "Main /admin/users",
};
const string marked = "c";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
app.Map("/admin", admin =>
{
    admin.Use(async (context, next) =>
    {
        Console.WriteLine($"Admin {context.Request.Path}");
        await next(context);
    });
});

app.Use(async (context, next) =>
{
    Console.WriteLine($"Main {context.Request.Path}");
    await next(context);
});

app.MapGet("/admin/users", () => "[]");
// --- end snippet statements ---

await app.StartAsync();
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
    await client.GetAsync("/admin/users");
await app.StopAsync();

Console.SetOut(stdout);
var printed = string.Join(", ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL middlewares-901: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS middlewares-901: printed \"{printed}\", only option {marked} matches");
return 0;
