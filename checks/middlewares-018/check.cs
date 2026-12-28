#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for middlewares-018 (marked answer: b).
// Runs the question's pipeline on Kestrel (Production, a loopback port; app.Run(handler) is the terminal middleware,
// so StartAsync starts the host) and compares the response to GET /admin/users with every option. Two controls: a
// path outside the branch reaches the last middleware, and the same branch built with UseWhen rejoins, as the
// explanation says.

const string marked = "b";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");

// --- snippet statements ---
var app = builder.Build();

app.Map("/admin", admin =>
{
    admin.Use(async (context, next) =>
    {
        context.Response.Headers["X-Audit"] = "on";
        await next(context);
    });
});

app.Run(context => context.Response.WriteAsync($"Shop at {context.Request.Path}"));
// --- end snippet statements ---

await app.StartAsync();
var admin = await GetAsync(app, "/admin/users");
var orders = await GetAsync(app, "/orders");
await app.StopAsync();

var other = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
other.Logging.ClearProviders();
other.WebHost.UseUrls("http://127.0.0.1:0");
var rejoining = other.Build();
rejoining.UseWhen(context => context.Request.Path.StartsWithSegments("/admin"), branch => branch.Use(async (context, next) =>
{
    context.Response.Headers["X-Audit"] = "on";
    await next(context);
}));
rejoining.Run(context => context.Response.WriteAsync($"Shop at {context.Request.Path}"));
await rejoining.StartAsync();
var useWhen = await GetAsync(rejoining, "/admin/users");
await rejoining.StopAsync();

var observed = $"/admin/users {admin}; /orders {orders}; with UseWhen {useWhen}";
var controls = orders == (200, "Shop at /orders", false) && useWhen == (200, "Shop at /admin/users", true);
var options = new Dictionary<string, bool>
{
    ["a"] = controls && admin is (200, "Shop at /admin/users", _),
    ["b"] = controls && admin == (404, "", true),
    ["c"] = controls && admin is (200, "Shop at /users", _),
    ["d"] = controls && admin == (404, "", false),
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL middlewares-018: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS middlewares-018: {observed}; only option {marked} matches");
return 0;

static async Task<(int Status, string Body, bool Audit)> GetAsync(WebApplication app, string path)
{
    using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    using var response = await client.GetAsync(path);
    return ((int)response.StatusCode, await response.Content.ReadAsStringAsync(), response.Headers.Contains("X-Audit"));
}
