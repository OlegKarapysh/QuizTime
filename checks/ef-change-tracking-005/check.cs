#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ef-change-tracking-005 (marked answer: c).
// Runs the question's statements unchanged against PostgreSQL 16 (QUIZTIME_PG) with one ShopContext. The harness's
// warehouse commits the status change on its own connection while the snippet waits. The check captures the last
// printed line, the commands the context sent and row 42 afterwards, and passes only if exactly one option matches
// and it is the marked one.

using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

const string marked = "c";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");
var sent = new List<string>();
var plain = new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options;

await using (var setup = new ShopContext(plain))
{
    await setup.Database.EnsureCreatedAsync();
    setup.Orders.Add(new Order { Id = 42, Status = "New" });
    await setup.SaveChangesAsync();
}

await using var db = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).AddInterceptors(new Capture(sent)).Options);
var warehouse = new Warehouse(connectionString);

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
var order = await db.Orders.SingleAsync(o => o.Id == 42);
Console.WriteLine(order.Status); // New

// The warehouse service commits status = 'Shipped' for order 42 meanwhile.
await warehouse.WaitForShipmentAsync(42);

var fresh = await db.Orders.SingleAsync(o => o.Id == 42);
Console.WriteLine($"{fresh.Status} {ReferenceEquals(order, fresh)}");
// --- end snippet statements ---

Console.SetOut(stdout);
var last = captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "";
var selects = sent.Count(sql => sql.StartsWith("SELECT", StringComparison.Ordinal));

await using var verify = new ShopContext(plain);
var stored = (await verify.Orders.AsNoTracking().SingleAsync(o => o.Id == 42)).Status;
var observed = $"last line \"{last}\"; the context sent {selects} SELECTs; row 42 status {stored}";

var options = new Dictionary<string, bool>
{
    ["a"] = last == "Shipped True" && selects == 2,
    ["b"] = last == "New True" && selects == 1,
    ["c"] = last == "New True" && selects == 2 && stored == "Shipped",
    ["d"] = last == "Shipped False",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ef-change-tracking-005: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ef-change-tracking-005: {observed}; only option {marked} matches");
return 0;

/// <summary>Stands in for the warehouse service: commits the status change on its own connection.</summary>
class Warehouse(string connectionString)
{
    public async Task WaitForShipmentAsync(int orderId)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""UPDATE "Orders" SET "Status" = 'Shipped' WHERE "Id" = $1""", connection);
        command.Parameters.Add(new NpgsqlParameter { Value = orderId });
        await command.ExecuteNonQueryAsync();
    }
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

class Order
{
    public int Id { get; set; }
    public string Status { get; set; } = "";
}
