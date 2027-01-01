#:sdk Microsoft.NET.Sdk.Web
#:package HotChocolate.AspNetCore@16.8.3
#:package HotChocolate.AspNetCore.Authorization@16.8.3
#:property PublishAot=false

// Check for graphql-004 (marked answer: a).
// Runs the question's types on Kestrel, and then once with each option's change. A signed-in user with the role Sales
// asks for the invoice of an order, and for the order alone. An option matches if the invoice is gone and the order is
// still there. Controls: the question's code hides the invoice field of the query and leaks the invoice of the order,
// users with the role Billing still read it with option a, and the changes of b and c are really in force.

using System.Security.Claims;
using System.Text.Encodings.Web;
using HotChocolate.Authorization;
using HotChocolate.Execution.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

const string marked = "a";
const string invoiceQuery = "{ invoice(id: 1) { total } }";
const string pathQuery = "{ order(id: 7) { invoice { total } } }";
const string orderQuery = "{ order(id: 7) { id status } }";

await using var question = await StartAsync(schema => schema.AddQueryType<Query>());
await using var ruleOnType = await StartAsync(schema => schema.AddQueryType<RuleOnType.Query>());
await using var ruleOnEndpoint = await StartAsync(schema => schema.AddQueryType<Query>(), endpoint => endpoint.RequireAuthorization());
await using var noIntrospection = await StartAsync(schema => schema.AddQueryType<Query>().DisableIntrospection());
await using var ruleOnOrder = await StartAsync(schema => schema.AddQueryType<RuleOnGetOrder.Query>());

var controls = !HasTotal(await AskAsync(question, invoiceQuery, "Sales")) &&
    HasTotal(await AskAsync(question, pathQuery, "Sales")) &&
    HasTotal(await AskAsync(ruleOnType, pathQuery, "Billing")) &&
    HasTotal(await AskAsync(ruleOnType, invoiceQuery, "Billing")) &&
    (await AskAsync(ruleOnEndpoint, orderQuery, role: null)).StartsWith("401", StringComparison.Ordinal) &&
    (await AskAsync(noIntrospection, "{ __schema { queryType { name } } }", "Sales")).Contains("Introspection is not allowed") &&
    (await SchemaFileAsync(noIntrospection)).Contains("invoice: Invoice");

var results = new Dictionary<string, (string Path, string Order)>();
foreach (var (option, app) in new[] { ("a", ruleOnType), ("b", ruleOnEndpoint), ("c", noIntrospection), ("d", ruleOnOrder) })
    results[option] = (await AskAsync(app, pathQuery, "Sales"), await AskAsync(app, orderQuery, "Sales"));

var matching = results
    .Where(result => controls && !HasTotal(result.Value.Path) && result.Value.Order.Contains("\"status\":\"paid\""))
    .Select(result => result.Key).ToArray();
var observed = $"controls {(controls ? "hold" : "don't hold")}; for a user without the role, " +
    string.Join("; ", results.Select(result => $"{result.Key}: {result.Value.Path} and {result.Value.Order}"));

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL graphql-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS graphql-004: {observed}; only option {marked} hides the invoice and keeps the order");
return 0;

static bool HasTotal(string answer) => answer.Contains("99.5");

static async Task<WebApplication> StartAsync(Action<IRequestExecutorBuilder> addTypes, Action<IEndpointConventionBuilder>? protect = null)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, RoleHeaderHandler>("test", null);
    builder.Services.AddAuthorization();
    builder.Services.AddSingleton<ShopStore>();
    addTypes(builder.Services.AddGraphQLServer().AddAuthorization());
    var app = builder.Build();
    app.UseAuthentication();
    app.UseAuthorization();
    var endpoint = app.MapGraphQL();
    protect?.Invoke(endpoint);
    await app.StartAsync();
    return app;
}

static async Task<string> AskAsync(WebApplication app, string query, string? role)
{
    using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    if (role is not null) client.DefaultRequestHeaders.Add("X-Role", role);
    using var response = await client.PostAsJsonAsync("/graphql", new { query });
    return $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}";
}

static async Task<string> SchemaFileAsync(WebApplication app)
{
    using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    return await client.GetStringAsync("/graphql/schema.graphql");
}

/// <summary>Signs a user in with the role that the request names; without one, the user is anonymous.</summary>
sealed class RoleHeaderHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Request.Headers["X-Role"] is not [{ } role]) return Task.FromResult(AuthenticateResult.NoResult());

        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], Scheme.Name));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(user, Scheme.Name)));
    }
}

public class ShopStore
{
    public Invoice? FindInvoice(int id) => new(id, 99.5m);

    public Order? FindOrder(int id) => new(id, "paid", FindInvoice(1));
}

namespace RuleOnType
{
    public class Query
    {
        [Authorize(Roles = ["Billing"])]
        public Invoice? GetInvoice(int id) => new(id, 99.5m);

        public Order? GetOrder(int id) => new(id, "paid", new Invoice(1, 99.5m));
    }

    public record Order(int Id, string Status, Invoice? Invoice);

    [Authorize(Roles = ["Billing"])]
    public record Invoice(int Id, decimal Total);
}

namespace RuleOnGetOrder
{
    public class Query
    {
        [Authorize(Roles = ["Billing"])]
        public Invoice? GetInvoice(int id, ShopStore store) => store.FindInvoice(id);

        [Authorize(Roles = ["Billing"])]
        public Order? GetOrder(int id, ShopStore store) => store.FindOrder(id);
    }
}

// --- snippet types ---
public class Query
{
    [Authorize(Roles = ["Billing"])]
    public Invoice? GetInvoice(int id, ShopStore store) => store.FindInvoice(id);

    public Order? GetOrder(int id, ShopStore store) => store.FindOrder(id);
}

public record Order(int Id, string Status, Invoice? Invoice);

public record Invoice(int Id, decimal Total);
