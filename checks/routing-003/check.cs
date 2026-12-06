#:sdk Microsoft.NET.Sdk.Web

// Check for routing-003 (marked answer: b).
// First runs the question's pipeline unchanged on Kestrel (Production, a loopback port) and confirms the bug:
// DELETE /orders/7 without an X-Admin-Key header returns 204 and deletes the order. Then it builds one app per
// option, each applying that option's change to a copy of the same pipeline (Guard below is the snippet's guard
// body), sends the same request, and passes only if exactly one option yields 403 with the order kept and it is
// the marked one. The unchanged copy must also return 204, so the copy matches the snippet.

const string marked = "b";
const string adminKey = "admin-key-for-the-check";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddSingleton<OrderStore>();
var app = builder.Build();

// --- snippet statements ---
app.Use(async (context, next) =>
{
    var adminOnly = context.GetEndpoint()?.Metadata.GetMetadata<AdminOnlyAttribute>();
    if (adminOnly is not null && context.Request.Headers["X-Admin-Key"] != adminKey)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }

    await next(context);
});

app.UseRouting();

app.MapDelete("/orders/{id:int}", (int id, OrderStore orders) =>
{
    orders.Delete(id);
    return Results.NoContent();
}).WithMetadata(new AdminOnlyAttribute());
// --- end snippet statements ---

var original = await Send(app);
var copy = await Send(Variant("unchanged"));
if (original != (204, true) || copy != (204, true))
{
    Console.Error.WriteLine($"FAIL routing-003: question code returned {original}, unchanged copy {copy}; expected (204, True) for both");
    return 1;
}

var results = new Dictionary<string, (int Status, bool Deleted)>();
foreach (var option in new[] { "a", "b", "c", "d" })
    results[option] = await Send(Variant(option));

var observed = string.Join(", ", results.Select(r => $"{r.Key}: {r.Value.Status}{(r.Value.Deleted ? " deleted" : " kept")}"));
var matching = results.Where(r => r.Value == (403, false)).Select(r => r.Key).ToArray();
if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL routing-003: {observed}; options giving 403 [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS routing-003: question code returned 204 and deleted the order; with each change {observed}; only option {marked} gives 403");
return 0;

// Sends DELETE /orders/7 without the header; returns the status and whether order 7 was deleted.
static async Task<(int Status, bool Deleted)> Send(WebApplication app)
{
    await app.StartAsync();
    int status;
    using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
    using (var response = await client.DeleteAsync("/orders/7"))
        status = (int)response.StatusCode;
    await app.StopAsync();
    return (status, app.Services.GetRequiredService<OrderStore>().Deleted.Contains(7));
}

// The question's pipeline with one option's change applied.
static WebApplication Variant(string option)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddSingleton<OrderStore>();
    var app = builder.Build();

    if (option == "c") MapDelete(app);

    if (option == "a") app.UseWhen(ctx => ctx.GetEndpoint() is not null, branch => branch.Use(Guard));
    else app.Use(Guard);

    if (option != "b") app.UseRouting();

    if (option == "d")
    {
        app.MapDelete("/orders/{id:int}", [AdminOnly] (int id, OrderStore orders) =>
        {
            orders.Delete(id);
            return Results.NoContent();
        });
    }
    else if (option != "c")
    {
        MapDelete(app);
    }

    return app;
}

static void MapDelete(WebApplication app) =>
    app.MapDelete("/orders/{id:int}", (int id, OrderStore orders) =>
    {
        orders.Delete(id);
        return Results.NoContent();
    }).WithMetadata(new AdminOnlyAttribute());

static async Task Guard(HttpContext context, RequestDelegate next)
{
    var adminOnly = context.GetEndpoint()?.Metadata.GetMetadata<AdminOnlyAttribute>();
    if (adminOnly is not null && context.Request.Headers["X-Admin-Key"] != adminKey)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }

    await next(context);
}

class AdminOnlyAttribute : Attribute;

class OrderStore
{
    public List<int> Deleted { get; } = [];

    public void Delete(int id) => Deleted.Add(id);
}
