#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ef-change-tracking-001 (marked answer: b).
// Runs the question's handler and Order unchanged against PostgreSQL 16 (QUIZTIME_PG): two contexts load order 42,
// A saves "Shipped", then B saves "Cancelled". It records how B's call ends, the UPDATE B sent and the stored status,
// and passes only if exactly one option matches and it is the marked one. A control confirms that Version is mapped
// to the xmin system column.

using System.ComponentModel.DataAnnotations;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

const string marked = "b";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");
var sentByB = new List<string>();
var plain = new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options;
var capturing = new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).AddInterceptors(new Capture(sentByB)).Options;

await using (var setup = new ShopContext(plain))
{
    await setup.Database.EnsureCreatedAsync();
    setup.Orders.Add(new Order { Id = 42, Status = "New" });
    await setup.SaveChangesAsync();
}

await using var contextA = new ShopContext(plain);
await using var contextB = new ShopContext(capturing);
var column = contextA.Model.FindEntityType(typeof(Order))!.FindProperty(nameof(Order.Version))!.GetColumnName();

var requestA = new OrderStatusHandler(contextA);
var requestB = new OrderStatusHandler(contextB);
var orderA = await requestA.LoadAsync(42);
var orderB = await requestB.LoadAsync(42);

await requestA.SetStatusAsync(orderA, "Shipped");
sentByB.Clear();

Exception? thrown = null;
try
{
    await requestB.SetStatusAsync(orderB, "Cancelled");
}
catch (Exception e)
{
    thrown = e;
}

await using var verify = new ShopContext(plain);
var stored = (await verify.Orders.AsNoTracking().SingleAsync(o => o.Id == 42)).Status;
var update = string.Join(" ", (sentByB.SingleOrDefault(sql => sql.StartsWith("UPDATE", StringComparison.Ordinal)) ?? "")
    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var filtersOnXmin = update.Contains("WHERE \"Id\" = @p1 AND xmin = @p2", StringComparison.Ordinal);
var observed = $"B {(thrown is null ? "completed" : $"threw {thrown.GetType().Name}")}; B sent \"{update}\"; stored status {stored}; Version column {column}";

var options = new Dictionary<string, bool>
{
    ["a"] = thrown is null && stored == "Shipped",
    ["b"] = thrown is DbUpdateConcurrencyException && filtersOnXmin && stored == "Shipped",
    ["c"] = thrown is null && stored == "Cancelled",
    ["d"] = Chain(thrown).OfType<PostgresException>().Any(e => e.SqlState == "40001"),
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (column != "xmin" || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ef-change-tracking-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}, Version mapped to xmin");
    return 1;
}

Console.WriteLine($"PASS ef-change-tracking-001: {observed}; only option {marked} matches");
return 0;

static IEnumerable<Exception> Chain(Exception? e)
{
    for (; e is not null; e = e.InnerException) yield return e;
}

class Capture(List<string> sent) : DbCommandInterceptor
{
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        sent.Add(command.CommandText);
        return ValueTask.FromResult(result);
    }
}

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

// --- snippet types ---
class OrderStatusHandler(ShopContext db)
{
    public Task<Order> LoadAsync(int id) =>
        db.Orders.SingleAsync(o => o.Id == id);

    public async Task SetStatusAsync(Order order, string status)
    {
        order.Status = status;
        await db.SaveChangesAsync();
    }
}

class Order
{
    public int Id { get; set; }
    public string Status { get; set; } = "";

    [Timestamp]
    public uint Version { get; set; }
}
