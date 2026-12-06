#:sdk Microsoft.NET.Sdk.Web

// Check for routing-002 (marked answer: b).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port), sends DELETE /users/7 without
// an X-Admin-Key header, and passes only if exactly one option matches the status and whether user 7 was deleted,
// and it is the marked one. A control request with the right key must get 204 too, so the endpoint itself works.

var options = new Dictionary<string, Func<int, bool, bool>>
{
    ["a"] = (status, deleted) => status == 403 && !deleted,
    ["b"] = (status, deleted) => status == 204 && deleted,
    ["c"] = (status, deleted) => status == 404 && !deleted,
    ["d"] = (status, deleted) => status == 500,
};
const string marked = "b";

var adminKey = "admin-key-for-the-check";
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddSingleton<UserStore>();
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

app.MapDelete("/users/{id:int}", (int id, UserStore users) =>
{
    users.Delete(id);
    return Results.NoContent();
}).WithMetadata(new AdminOnlyAttribute());
// --- end snippet statements ---

var store = app.Services.GetRequiredService<UserStore>();
int status, controlStatus;
bool deleted;
await app.StartAsync();
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
{
    using (var response = await client.DeleteAsync("/users/7"))
        status = (int)response.StatusCode;
    deleted = store.Deleted.Contains(7);

    using var control = new HttpRequestMessage(HttpMethod.Delete, "/users/8");
    control.Headers.Add("X-Admin-Key", adminKey);
    using (var response = await client.SendAsync(control))
        controlStatus = (int)response.StatusCode;
}
await app.StopAsync();

if (controlStatus != 204 || !store.Deleted.Contains(8))
{
    Console.Error.WriteLine($"FAIL routing-002: control DELETE /users/8 with the key returned {controlStatus}; expected 204 and user 8 deleted");
    return 1;
}

var matching = options.Where(o => o.Value(status, deleted)).Select(o => o.Key).ToArray();
if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL routing-002: DELETE /users/7 returned {status}, user 7 deleted: {deleted}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS routing-002: DELETE /users/7 without the key returned {status} and deleted user 7: {deleted}; only option {marked} matches");
return 0;

class AdminOnlyAttribute : Attribute;

class UserStore
{
    public List<int> Deleted { get; } = [];

    public void Delete(int id) => Deleted.Add(id);
}
