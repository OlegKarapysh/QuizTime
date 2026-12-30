#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:package xunit.v3.assert@4.0.4
#:property PublishAot=false

// Check for integration-testing-002 (marked answer: d).
// Runs the question's test on PostgreSQL 16; its assert must pass. The context must have sent one query, for the
// order only (c needs none). A new context, as in production, reads the same single order from the same database and
// must get 0, which rules out b and a. The query must return the object that the test has added, and that gives 50 even
// when the context doesn't track the line any more. After ChangeTracker.Clear the test's own context must get 0 too.

using Microsoft.EntityFrameworkCore;
using Xunit;

const string marked = "d";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");
var queries = new List<string>();

await using (var setup = NewContext())
{
    await setup.Database.EnsureCreatedAsync();
}

await using var db = NewContext();
queries.Clear();

// --- snippet statements ---
// The test. `db` is a ShopContext for an empty test database.
db.Orders.Add(new Order { Id = 7, Lines = { new OrderLine { Price = 50 } } });
await db.SaveChangesAsync();

var total = await new OrderService(db).GetTotalAsync(7);

Assert.Equal(50, total);
// --- end snippet statements ---

var selects = queries.Where(q => q.Contains("SELECT")).ToList();
var linesQueried = selects.Any(q => q.Contains("OrderLine"));
await using var production = NewContext();
var inProduction = await new OrderService(production).GetTotalAsync(7);
var ordersInDatabase = await production.Orders.CountAsync();
var added = db.Orders.Local.Single();
var sameObject = ReferenceEquals(added, await db.Orders.SingleAsync(o => o.Id == 7));
db.Entry(added.Lines[0]).State = EntityState.Detached;
var lineUntracked = await new OrderService(db).GetTotalAsync(7);
db.ChangeTracker.Clear();
var cleared = await new OrderService(db).GetTotalAsync(7);

var controls = total == 50 && inProduction == 0;
var observed = $"the test gets {total:0} and sends {selects.Count} query, for the lines too: {linesQueried}; a new context gets {inProduction:0} with "
    + $"{ordersInDatabase} order in the database; the query returns the added object: {sameObject}; the test's context gets "
    + $"{lineUntracked:0} without tracking the line and {cleared:0} after ChangeTracker.Clear";
var options = new Dictionary<string, bool>
{
    ["c"] = selects.Count == 0,
    ["d"] = selects.Count == 1 && !linesQueried && sameObject && lineUntracked == 50 && cleared == 0,
    // The new context reads the same single order from the same database.
    ["a"] = inProduction == 50 && ordersInDatabase == 1,
    ["b"] = inProduction == 50,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL integration-testing-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS integration-testing-002: {observed}; only option {marked} matches");
return 0;

ShopContext NewContext() => new(connectionString, queries);

class ShopContext(string connectionString, List<string> queries) : DbContext
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseNpgsql(connectionString).LogTo(queries.Add, [Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.CommandExecuted]);
}

class Order
{
    public int Id { get; set; }
    public List<OrderLine> Lines { get; } = [];
}

class OrderLine
{
    public int Id { get; set; }
    public decimal Price { get; set; }
}

// --- snippet types ---
class OrderService(ShopContext db)
{
    public async Task<decimal> GetTotalAsync(int id)
    {
        var order = await db.Orders.SingleAsync(o => o.Id == id);
        return order.Lines.Sum(l => l.Price);
    }
}
