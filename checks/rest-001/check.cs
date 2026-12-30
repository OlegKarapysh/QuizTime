#:sdk Microsoft.NET.Sdk.Web
#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for rest-001 (marked answer: a).
// Runs the question's endpoint on two Kestrel servers with one PostgreSQL 16 database. Both get the same key, and
// neither saves before both have looked for it; that must give two orders. The same happens with each option's
// change. An option matches if there's one order and both clients get it. A repeat after the first request is done
// must already work.

using System.Collections.Concurrent;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

const string marked = "a";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

await using (var setup = NewContext())
{
    await setup.Database.EnsureCreatedAsync();
}

using var http = new HttpClient();
var servers = new[] { await StartServerAsync(), await StartServerAsync() };

// Repeats after the first request is done must work in the question's code already.
var key = Guid.NewGuid();
await PostAsync(servers[0], "/orders", key);
await PostAsync(servers[1], "/orders", key);
var later = await CountAsync(key);

var today = await SendTwiceAsync("/orders");
var results = new Dictionary<string, string>
{
    ["b"] = await SendTwiceAsync("/orders-dictionary"),
    ["c"] = await SendTwiceAsync("/orders-transaction"),
    ["d"] = await SendTwiceAsync("/orders-second-look"),
};
await using (var db = NewContext())
{
    await db.Database.ExecuteSqlRawAsync("""TRUNCATE "Orders"; CREATE UNIQUE INDEX ON "Orders" ("RequestKey")""");
}

results["a"] = await SendTwiceAsync("/orders-unique");

var controls = later == 1 && today == "2 orders";
var observed = $"a repeat after the first request gives {later} order; two requests at the same time on two servers: {today}; "
    + string.Join(", ", results.OrderBy(r => r.Key).Select(r => $"{r.Key} {r.Value}"));
var options = results.ToDictionary(r => r.Key, r => r.Value == "1 order, the same for both");
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL rest-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS rest-001: {observed}; only option {marked} matches");
return 0;

// Sends one key to both servers. Neither may save before both have come that far, as when the second request arrives
// while the first one is running. If only one gets there, it goes on after three seconds.
async Task<string> SendTwiceAsync(string path)
{
    var key = Guid.NewGuid();
    SaveGate.Current = new Barrier(2);
    var ids = await Task.WhenAll(servers.Select(server => PostAsync(server, path, key)));
    SaveGate.Current = null;
    return await CountAsync(key) == 1 && ids[0] == ids[1] ? "1 order, the same for both" : $"{await CountAsync(key)} orders";
}

async Task<int> PostAsync(WebApplication server, string path, Guid key)
{
    using var request = new HttpRequestMessage(HttpMethod.Post, server.Urls.First() + path);
    request.Headers.Add("Idempotency-Key", $"{key}");
    request.Content = JsonContent.Create(new NewOrder(50));
    using var response = await http.SendAsync(request);
    return (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Order>())!.Id;
}

async Task<int> CountAsync(Guid key)
{
    await using var db = NewContext();
    return await db.Orders.CountAsync(o => o.RequestKey == key);
}

ShopContext NewContext() => new(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options);

#pragma warning disable format
async Task<WebApplication> StartServerAsync()
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddDbContext<ShopContext>(options => options.UseNpgsql(connectionString).AddInterceptors(new SaveGate()));
    var app = builder.Build();

// --- snippet statements ---
app.MapPost("/orders", async (
    [FromHeader(Name = "Idempotency-Key")] Guid key, NewOrder request, ShopContext db) =>
{
    var existing = await db.Orders.SingleOrDefaultAsync(o => o.RequestKey == key);
    if (existing is not null) return Results.Ok(existing);

    var order = new Order { RequestKey = key, Total = request.Total };
    db.Orders.Add(order);
    await db.SaveChangesAsync();
    return Results.Created($"/orders/{order.Id}", order);
});
// --- end snippet statements ---

    app.MapPost("/orders-unique", async ([FromHeader(Name = "Idempotency-Key")] Guid key, NewOrder request, ShopContext db) =>
    {
        if (await FindAsync(db, key) is { } existing) return Results.Ok(existing);
        try
        {
            return await SaveAsync(db, key, request);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Results.Ok(await FindAsync(db, key));
        }
    });

    app.MapPost("/orders-transaction", async ([FromHeader(Name = "Idempotency-Key")] Guid key, NewOrder request, ShopContext db) =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (await FindAsync(db, key) is { } existing) return Results.Ok(existing);
        var result = await SaveAsync(db, key, request);
        await transaction.CommitAsync();
        return result;
    });

    app.MapPost("/orders-second-look", async ([FromHeader(Name = "Idempotency-Key")] Guid key, NewOrder request, ShopContext db) =>
        await FindAsync(db, key) is { } existing || (existing = await FindAsync(db, key)) is not null
            ? Results.Ok(existing)
            : await SaveAsync(db, key, request));

    // Each server is a process of its own, so each has its own static dictionary.
    var used = new ConcurrentDictionary<Guid, bool>();
    app.MapPost("/orders-dictionary", async ([FromHeader(Name = "Idempotency-Key")] Guid key, NewOrder request, ShopContext db) =>
        used.TryAdd(key, true) ? await SaveAsync(db, key, request) : Results.Ok(await FindAsync(db, key)));

    await app.StartAsync();
    return app;
}
#pragma warning restore format

static Task<Order?> FindAsync(ShopContext db, Guid key) => db.Orders.AsNoTracking().SingleOrDefaultAsync(o => o.RequestKey == key);

static async Task<IResult> SaveAsync(ShopContext db, Guid key, NewOrder request)
{
    var order = new Order { RequestKey = key, Total = request.Total };
    db.Orders.Add(order);
    await db.SaveChangesAsync();
    return Results.Created($"/orders/{order.Id}", order);
}

class SaveGate : SaveChangesInterceptor
{
    public static Barrier? Current { get; set; }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Current is { } gate) await Task.Run(() => gate.SignalAndWait(TimeSpan.FromSeconds(3)), cancellationToken);
        return result;
    }
}

record NewOrder(decimal Total);

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

class Order
{
    public int Id { get; set; }
    public Guid RequestKey { get; set; }
    public decimal Total { get; set; }
}
