#:sdk Microsoft.NET.Sdk.Web
#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ef-core-002 (marked answer: a).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port) against PostgreSQL 16 (QUIZTIME_PG),
// with tenant A owning 2 orders and tenant B 3. A harness startup filter signs a request in with a tenant_id claim
// when it carries X-Test-Tenant. One HttpClient on one connection sends, in turn: anonymous, A, anonymous, B,
// anonymous. Controls: two DI scopes alive at once get different instances; one scope after another gets the same
// instance with TenantId kept; Npgsql connection pooling is off, so a leak can't come from a reused connection.
// Option a: the anonymous calls count the previous tenant's orders and the instance is reused. Option b: every call
// returns the same count, because the filter is frozen. Option c: concurrent scopes share an instance. Option d:
// without connection pooling the leak is gone. It passes only if exactly the marked option matches.

using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Npgsql;

const string marked = "a";
var tenantA = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a");
var tenantB = Guid.Parse("bbbbbbbb-0000-0000-0000-00000000000b");

var server = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");
var connectionString = new NpgsqlConnectionStringBuilder(server) { Pooling = false }.ConnectionString;

await using (var setup = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options))
{
    await setup.Database.EnsureCreatedAsync();
    setup.Orders.AddRange(
        new Order { TenantId = tenantA }, new Order { TenantId = tenantA },
        new Order { TenantId = tenantB }, new Order { TenantId = tenantB }, new Order { TenantId = tenantB });
    await setup.SaveChangesAsync();
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddTransient<IStartupFilter, TestSignIn>();

// --- snippet statements ---
builder.Services.AddDbContextPool<ShopContext>(o => o.UseNpgsql(connectionString));
var app = builder.Build();

app.Use(async (context, next) =>
{
    if (context.User.FindFirst("tenant_id") is { } claim)
    {
        var db = context.RequestServices.GetRequiredService<ShopContext>();
        db.TenantId = Guid.Parse(claim.Value);
    }
    await next(context);
});

app.MapGet("/orders/count", (ShopContext db) => db.Orders.CountAsync());
// --- end snippet statements ---

await app.StartAsync();
var counts = new List<string>();
using (var client = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = 1 }) { BaseAddress = new Uri(app.Urls.First()) })
{
    foreach (var tenant in new Guid?[] { null, tenantA, null, tenantB, null })
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/orders/count");
        if (tenant is { } id) request.Headers.Add("X-Test-Tenant", id.ToString());
        using var response = await client.SendAsync(request);
        counts.Add($"{(tenant is null ? "anonymous" : tenant == tenantA ? "A" : "B")}={await response.Content.ReadAsStringAsync()}");
    }
}

// Controls on the same pool, after the requests. The pool holds one instance here, so a scope after another gets it back.
ShopContext leased;
await using (var scope = app.Services.CreateAsyncScope())
{
    leased = scope.ServiceProvider.GetRequiredService<ShopContext>();
    leased.TenantId = tenantA;
}
bool reusedWithTenant;
await using (var scope = app.Services.CreateAsyncScope())
{
    var next = scope.ServiceProvider.GetRequiredService<ShopContext>();
    reusedWithTenant = ReferenceEquals(leased, next) && next.TenantId == tenantA;
}

bool concurrentShared;
await using (var first = app.Services.CreateAsyncScope())
await using (var second = app.Services.CreateAsyncScope())
{
    concurrentShared = ReferenceEquals(
        first.ServiceProvider.GetRequiredService<ShopContext>(), second.ServiceProvider.GetRequiredService<ShopContext>());
}
await app.StopAsync();

var sequence = string.Join(", ", counts);
var observed = $"responses [{sequence}]; concurrent scopes share an instance: {concurrentShared}; "
    + $"next scope reuses the instance with TenantId kept: {reusedWithTenant}; Npgsql pooling off";
var leaks = sequence == "anonymous=0, A=2, anonymous=2, B=3, anonymous=3";

var options = new Dictionary<string, bool>
{
    ["a"] = leaks && reusedWithTenant && !concurrentShared,
    ["b"] = counts.Select(c => c.Split('=')[1]).Distinct().Count() == 1,
    ["c"] = concurrentShared,
    ["d"] = sequence == "anonymous=0, A=2, anonymous=0, B=3, anonymous=0",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ef-core-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ef-core-002: {observed}; only option {marked} matches");
return 0;

/// <summary>Stands in for authentication: a request with X-Test-Tenant is signed in with that tenant_id claim.</summary>
class TestSignIn : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, nextMiddleware) =>
        {
            if (context.Request.Headers["X-Test-Tenant"] is [{ } tenant])
                context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("tenant_id", tenant)], "Test"));
            await nextMiddleware(context);
        });
        next(app);
    };
}

// --- snippet types ---
class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public Guid TenantId { get; set; }
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder model) =>
        model.Entity<Order>().HasQueryFilter(o => o.TenantId == TenantId);
}

class Order
{
    public int Id { get; set; }
    public Guid TenantId { get; set; }
}
