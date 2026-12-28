#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for authorization-003 (marked answer: b).
// Runs the question's endpoint unchanged and one variant per option on Kestrel (Production, a loopback port). Ana and
// Ben are signed in with a test authentication scheme that builds the claims a validated token would carry: role,
// customer_id and scope. Ben asks for Ana's order with everything the stem gives him: the id from her link, her
// customer number and his own token. An option is right if Ben gets no order while Ana still gets hers. The endpoint
// of the question itself must leak the order.

using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

const string marked = "b";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, CustomerAuthentication>("Test", null);
builder.Services.AddAuthorization();
builder.Services.AddSingleton<OrderStore>();
var app = builder.Build();

// --- snippet statements ---
app.MapGet("/orders/{id}", async (string id, OrderStore orders) =>
{
    Order? order = await orders.FindAsync(id);

    return order is null ? Results.NotFound() : Results.Ok(order);
}).RequireAuthorization(policy => policy.RequireRole("Customer"));
// --- end snippet statements ---

app.MapGet("/a/{id}", async (string id, string customerId, OrderStore orders) =>
{
    Order? order = await orders.FindAsync(id);
    return order is null || order.CustomerId != customerId ? Results.NotFound() : Results.Ok(order);
}).RequireAuthorization(policy => policy.RequireRole("Customer"));

app.MapGet("/b/{id}", async (string id, OrderStore orders, ClaimsPrincipal user) =>
{
    Order? order = await orders.FindAsync(id);
    return order is null || order.CustomerId != user.FindFirstValue("customer_id") ? Results.NotFound() : Results.Ok(order);
}).RequireAuthorization(policy => policy.RequireRole("Customer"));

app.MapGet("/d/{id}", async (string id, OrderStore orders) =>
{
    Order? order = await orders.FindAsync(id);
    return order is null ? Results.NotFound() : Results.Ok(order);
}).RequireAuthorization(policy => policy.RequireRole("Customer").RequireClaim("scope", "orders.read"));

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

var urls = new Dictionary<string, string>
{
    ["question"] = "/orders/1017",
    ["a"] = "/a/1017?customerId=C-ANA",
    ["b"] = "/b/1017",
    ["c"] = $"/orders/{OrderStore.GuidId}",
    ["d"] = "/d/1017",
};
var statuses = new Dictionary<string, (int Ana, int Ben)>();
foreach (var (id, url) in urls) statuses[id] = (await GetAs("C-ANA", url), await GetAs("C-BEN", url));
await app.StopAsync();

var observed = $"Ana/Ben: {string.Join(", ", statuses.Select(s => $"{s.Key} {s.Value.Ana}/{s.Value.Ben}"))}";
var leaks = statuses["question"] == (200, 200);
var options = statuses.Where(s => s.Key != "question").ToDictionary(s => s.Key, s => leaks && s.Value == (200, 404));
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL authorization-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS authorization-003: {observed}; only option {marked} matches");
return 0;

async Task<int> GetAs(string customerId, string url)
{
    using var request = new HttpRequestMessage(HttpMethod.Get, url);
    request.Headers.Add("X-Customer", customerId);
    using var response = await client.SendAsync(request);
    return (int)response.StatusCode;
}

sealed record Order(string Id, string CustomerId, decimal Total);

sealed class OrderStore
{
    public const string GuidId = "0f8fad5b-d9cb-469f-a165-70867728950e";
    readonly Order[] orders = [new("1017", "C-ANA", 49.90m), new(GuidId, "C-ANA", 12.50m)];
    public Task<Order?> FindAsync(string id) => Task.FromResult(orders.SingleOrDefault(o => o.Id == id));
}

sealed class CustomerAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        Claim[] claims = [new(ClaimTypes.Role, "Customer"), new("customer_id", Request.Headers["X-Customer"].ToString()), new("scope", "orders.read")];
        return Task.FromResult(AuthenticateResult.Success(new(new(new ClaimsIdentity(claims, "Test")), "Test")));
    }
}
