#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.AspNetCore.Mvc.Testing@10.0.16
#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:package xunit.v3.assert@4.0.4
#:property PublishAot=false

// Check for integration-testing-003 (marked answer: c).
// This file is both the API and the test; both use the same PostgreSQL 16 database. The question's test must fail
// with 404 instead of 200. Then the check repeats its steps: a query in the test's transaction must find the order (b
// needs none), and the API, which was started long before, must answer 404 before a commit and 200 after it (d and a
// need 404 there).

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Sdk;

const string marked = "c";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

// Started by the factory, this file is the Shop's API.
if (args.Length > 0)
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Logging.ClearProviders();
    builder.Services.AddDbContext<ShopContext>(options => options.UseNpgsql(connectionString));
    var app = builder.Build();
    app.MapGet("/orders/{id:int}", async (int id, ShopContext db) =>
        await db.Orders.FindAsync(id) is { } order ? Results.Ok(order) : Results.NotFound());
    app.Run();
    return 0;
}

// The factory looks for a solution file to find the app's content root. A file-based app has none, so say where it is.
Environment.SetEnvironmentVariable(
    $"ASPNETCORE_TEST_CONTENTROOT_{typeof(Program).Assembly.GetName().Name!.ToUpperInvariant()}", AppContext.BaseDirectory);
await using var factory = new WebApplicationFactory<Program>();
using var client = factory.CreateClient();
await using var db = NewContext();
await db.Database.EnsureCreatedAsync();
await client.GetAsync("/orders/1");

var failure = "";
try
{
    await TestAsync();
}
catch (EqualException exception)
{
    failure = string.Join(", ", exception.Message.Split('\n').Skip(1).Select(line => string.Join(' ', line.Split(' ', StringSplitOptions.RemoveEmptyEntries))));
}

// The same steps, with a look from inside the transaction and a commit at the end. The API has been running all the time.
await using var seeding = NewContext();
await using var open = await seeding.Database.BeginTransactionAsync();
seeding.Orders.Add(new Order { Id = 8 });
await seeding.SaveChangesAsync();
var inside = await seeding.Orders.AsNoTracking().CountAsync(o => o.Id == 8);
var before = (int)(await client.GetAsync("/orders/8")).StatusCode;
await open.CommitAsync();
var after = (int)(await client.GetAsync("/orders/8")).StatusCode;

var controls = failure.Contains("Expected: 200") && failure.Contains("Actual: 404") && before == 404;
var observed = $"the test fails with [{failure.Trim(',', ' ')}]; a query in the test's transaction finds {inside} order while the API answers {before}; "
    + $"after a commit the API answers {after}";
var options = new Dictionary<string, bool>
{
    ["a"] = after == 404,
    ["b"] = inside == 0,
    ["c"] = inside == 1 && after == 200,
    ["d"] = after == 404,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL integration-testing-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS integration-testing-003: {observed}; only option {marked} matches");
return 0;

ShopContext NewContext() => new(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options);

#pragma warning disable format
async Task TestAsync()
{
// --- snippet statements ---
await using var transaction = await db.Database.BeginTransactionAsync();
db.Orders.Add(new Order { Id = 7 });
await db.SaveChangesAsync();

var response = await client.GetAsync("/orders/7");

Assert.Equal(200, (int)response.StatusCode);
await transaction.RollbackAsync();
// --- end snippet statements ---
}
#pragma warning restore format

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

class Order
{
    public int Id { get; set; }
}
