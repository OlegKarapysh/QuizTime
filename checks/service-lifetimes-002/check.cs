#:sdk Microsoft.NET.Sdk.Web
#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for service-lifetimes-002 (marked answer: a).
// Builds the question's registrations unchanged twice: as a Development WebApplication, recording whether
// Build() fails and with what message, and as a Production one against the PostgreSQL 16 database in
// QUIZTIME_PG. In Production it resolves PriceCache from two request scopes and makes two cache misses
// overlap: a command interceptor, added outside the snippet, holds the first query open until the second
// call has run, so the overlap doesn't depend on timing. It passes only if exactly one option matches what
// was observed and it is the marked one:
// a: Development fails at startup with "Cannot consume scoped service", Production builds, both scopes get
//    the same PriceCache, and the overlapping miss throws "A second operation was started on this context".
// b: Production builds, and both overlapping misses succeed.
// c: Production builds, but resolving PriceCache throws "Cannot consume scoped service".
// d: Production builds, the overlapping misses both succeed, and the second waited for the first.

using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

const string marked = "a";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("Set QUIZTIME_PG to an empty PostgreSQL 16 database.");
await using (var setup = NpgsqlDataSource.Create(connectionString))
{
    await setup.CreateCommand("""
        CREATE TABLE "Products" ("Id" int PRIMARY KEY, "Price" numeric NOT NULL);
        INSERT INTO "Products" VALUES (1, 9.99), (2, 24.50);
        """).ExecuteNonQueryAsync();
}

// Production, with the interceptor added outside the snippet.
var gate = new HoldFirstQuery();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.Services.ConfigureDbContext<ShopDb>(o => o.AddInterceptors(gate));
var registeredBefore = builder.Services.Count;

// --- snippet statements ---
builder.Services.AddDbContext<ShopDb>(o => o.UseNpgsql(connectionString));
builder.Services.AddSingleton<PriceCache>();
// --- end snippet statements ---

// Development: the same registrations, replayed into a Development app. Does it start?
var development = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
development.Logging.ClearProviders();
foreach (var registration in builder.Services.Skip(registeredBefore)) development.Services.Add(registration);
string? developmentError = null;
try
{
    development.Build();
}
catch (AggregateException e)
{
    developmentError = string.Join(" | ", e.InnerExceptions.Select(i => i.Message));
}

// Production: what happens when two requests miss the cache at once?
var app = builder.Build();
PriceCache? first = null, second = null;
string? resolveError = null, secondError = null;
var secondWaited = false;
decimal? firstPrice = null, secondPrice = null;
try
{
    using (var scope = app.Services.CreateScope()) first = scope.ServiceProvider.GetRequiredService<PriceCache>();
    using (var scope = app.Services.CreateScope()) second = scope.ServiceProvider.GetRequiredService<PriceCache>();

    var firstCall = first.GetAsync(1);
    await gate.FirstQueryStarted.WaitAsync(TimeSpan.FromSeconds(30));
    var secondCall = second.GetAsync(2);
    try
    {
        // A second call that queues behind the first can't finish while the first is held.
        secondWaited = await Task.WhenAny(secondCall, Task.Delay(TimeSpan.FromSeconds(2))) != secondCall;
        gate.Release();
        secondPrice = await secondCall;
    }
    catch (InvalidOperationException e)
    {
        secondError = e.Message;
    }

    gate.Release();
    firstPrice = await firstCall;
}
catch (InvalidOperationException e) when (e.Message.Contains("Cannot consume scoped service"))
{
    resolveError = e.Message;
}

await app.DisposeAsync();

var developmentFailed = developmentError?.Contains("Cannot consume scoped service 'ShopDb' from singleton 'PriceCache'") == true;
var productionShared = ReferenceEquals(first, second);
var secondOperation = secondError?.Contains("A second operation was started on this context instance") == true;
var claims = new Dictionary<string, bool>
{
    ["a"] = developmentFailed && productionShared && secondOperation && firstPrice == 9.99m,
    ["b"] = resolveError is null && secondPrice == 24.50m && firstPrice == 9.99m && !secondWaited,
    ["c"] = resolveError is not null,
    ["d"] = resolveError is null && secondPrice == 24.50m && firstPrice == 9.99m && secondWaited,
};
var observed = $"Development Build() error \"{developmentError}\"; Production: same PriceCache in both scopes {productionShared}, " +
               $"resolve error \"{resolveError}\", first miss {firstPrice?.ToString() ?? "failed"}, " +
               $"overlapping miss {(secondError is null ? secondPrice?.ToString() : $"threw \"{secondError}\"")}";
var matching = claims.Where(c => c.Value).Select(c => c.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL service-lifetimes-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS service-lifetimes-002: {observed}; only option {marked} matches");
return 0;

// Holds the first query open until Release, so a second call starts while it's still running.
sealed class HoldFirstQuery : DbCommandInterceptor
{
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _queries;

    public Task FirstQueryStarted => _started.Task;
    public void Release() => _released.TrySetResult();

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Increment(ref _queries) == 1)
        {
            _started.TrySetResult();
            await _released.Task;
        }

        return result;
    }
}

// --- snippet types ---
public sealed class PriceCache(ShopDb db)
{
    private readonly ConcurrentDictionary<int, decimal> _prices = new();

    public async Task<decimal> GetAsync(int productId)
    {
        if (_prices.TryGetValue(productId, out var price)) return price;

        price = await db.Products.Where(p => p.Id == productId)
            .Select(p => p.Price).SingleAsync();
        _prices[productId] = price;
        return price;
    }
}

public sealed class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
}

public sealed class Product
{
    public int Id { get; set; }
    public decimal Price { get; set; }
}
