#:package Microsoft.EntityFrameworkCore.InMemory@10.0.16
#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:package xunit.v3.assert@4.0.4
#:property PublishAot=false

// Check for integration-testing-001 (marked answer: b).
// Runs the question's test, which must fail because nothing is thrown. Then it adds the same two customers with each
// option's change: in memory after EnsureCreatedAsync (a) or from two contexts (c), on PostgreSQL 16 with tables from
// the model (b), and in memory after MigrateAsync (d). An option matches if the second customer is refused.

using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Sdk;

const string marked = "b";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

var failure = "";
try
{
    await TestAsync();
}
catch (ThrowsException exception)
{
    failure = exception.Message.Split('\n')[0].Trim();
}

DbContextOptions<ShopContext> InMemory(string name) => new DbContextOptionsBuilder<ShopContext>().UseInMemoryDatabase(name).Options;
var postgres = new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options;
var created = await AddTwiceAsync(InMemory("created"), create: true, contexts: 1);
var twoContexts = await AddTwiceAsync(InMemory("two contexts"), create: true, contexts: 2);
var real = await AddTwiceAsync(postgres, create: true, contexts: 1);
var migrated = "";
try
{
    await new ShopContext(InMemory("migrated")).Database.MigrateAsync();
    migrated = await AddTwiceAsync(InMemory("migrated"), create: false, contexts: 1);
}
catch (InvalidOperationException exception)
{
    migrated = exception.Message.Split('.')[0];
}

var controls = failure.Contains("No exception was thrown");
var observed = $"the test fails with [{failure}]; the second customer in memory after EnsureCreatedAsync: {created}, from another context: {twoContexts}; "
    + $"on PostgreSQL: {real}; MigrateAsync in memory: {migrated}";
var options = new Dictionary<string, bool>
{
    ["a"] = created == "refused",
    ["b"] = real == "refused",
    ["c"] = twoContexts == "refused",
    ["d"] = migrated == "refused",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL integration-testing-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS integration-testing-001: {observed}; only option {marked} matches");
return 0;

static async Task<string> AddTwiceAsync(DbContextOptions<ShopContext> options, bool create, int contexts)
{
    var db = new ShopContext(options);
    if (create) await db.Database.EnsureCreatedAsync();
    db.Customers.Add(new Customer { Email = "ann@shop.test" });
    await db.SaveChangesAsync();
    if (contexts == 2) db = new ShopContext(options);
    db.Customers.Add(new Customer { Email = "ann@shop.test" });
    try
    {
        await db.SaveChangesAsync();
        return "saved";
    }
    catch (DbUpdateException)
    {
        return "refused";
    }
}

#pragma warning disable format
async Task TestAsync()
{
// --- snippet statements ---
var options = new DbContextOptionsBuilder<ShopContext>()
    .UseInMemoryDatabase("customers")
    .Options;
await using var db = new ShopContext(options);
db.Customers.Add(new Customer { Email = "ann@shop.test" });
await db.SaveChangesAsync();

db.Customers.Add(new Customer { Email = "ann@shop.test" });

await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
// --- end snippet statements ---
}
#pragma warning restore format

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Customer>().HasIndex(c => c.Email).IsUnique();
}

class Customer
{
    public int Id { get; set; }
    public required string Email { get; set; }
}
