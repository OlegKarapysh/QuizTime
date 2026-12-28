#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ef-change-tracking-007 (marked answer: a, d).
// Runs the question's statements unchanged against PostgreSQL 16 (QUIZTIME_PG). An interceptor records the number of
// rows that the ExecuteUpdate changed, and right before SaveChanges a second connection counts the rows in the table.
// If the last statement throws, the handler for unhandled exceptions decides.

using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

string[] marked = ["a", "d"];

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");
var plain = new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options;
await using (var setup = new ShopContext(plain))
{
    await setup.Database.EnsureCreatedAsync();
    setup.Orders.Add(new Order { Id = 42, Status = "New", Total = 100m });
    await setup.SaveChangesAsync();
}

var bulk = new BulkRows();
// Not disposed: the handler below still reads its change tracker after the exception.
var db = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).AddInterceptors(bulk).Options);
var storedBeforeSave = -1;
db.SavingChanges += (_, _) =>
{
    using var other = new ShopContext(plain);
    storedBeforeSave = other.Orders.Count();
};

AppDomain.CurrentDomain.UnhandledException += (_, e) => Environment.Exit(Report(e.ExceptionObject.GetType().Name));

// --- snippet statements ---
var order = await db.Orders.SingleAsync(o => o.Id == 42);
order.Total = 120;

var rows = await db.Orders
    .Where(o => o.Total == 120)
    .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, "Big"));

await db.Orders.Where(o => o.Id == 42).ExecuteDeleteAsync();

await db.SaveChangesAsync();
// --- end snippet statements ---

return Report("no error");

int Report(string saved)
{
    var tracked = db.ChangeTracker.Entries().Count();
    var observed = $"ExecuteUpdate changed {bulk.Updated} rows; rows stored before SaveChanges {storedBeforeSave}; tracked entities {tracked}; SaveChanges: {saved}";
    var options = new Dictionary<string, bool>
    {
        ["a"] = bulk.Updated == 0,
        ["b"] = bulk.Updated == 1,
        ["c"] = storedBeforeSave == 1,
        ["d"] = saved == nameof(DbUpdateConcurrencyException),
        ["e"] = saved == "no error" && tracked == 0,
    };
    var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

    if (!matching.SequenceEqual(marked))
    {
        Console.Error.WriteLine($"FAIL ef-change-tracking-007: {observed}; true options [{string.Join(", ", matching)}]; marked [{string.Join(", ", marked)}]");
        return 1;
    }

    Console.WriteLine($"PASS ef-change-tracking-007: {observed}; exactly the marked options [{string.Join(", ", marked)}] are true");
    return 0;
}

class BulkRows : DbCommandInterceptor
{
    public int Updated { get; private set; } = -1;

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        if (command.CommandText.StartsWith("UPDATE", StringComparison.Ordinal) && command.CommandText.Contains("\"Status\""))
        {
            Updated = result;
        }

        return ValueTask.FromResult(result);
    }
}

class Order
{
    public int Id { get; set; }
    public string Status { get; set; } = "";
    public decimal Total { get; set; }
}

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}
