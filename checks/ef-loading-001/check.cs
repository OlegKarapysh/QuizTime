#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.2
#:property PublishAot=false

// Check for ef-loading-001 (marked answer: a).
// Seeds the question's data in the PostgreSQL 16 database in QUIZTIME_PG: customer 7 with 200 orders, each with
// 50 lines and 4 payments. Runs the question's query unchanged on EF Core 10 and Npgsql 10 with no query splitting
// configured, records every command EF Core sends with its parameters, then runs each recorded command again with
// Npgsql to count the rows it returns. Options differ in the number of commands and rows. Passes only if exactly
// one option matches and it is the marked one. Exit code 0 = pass.

using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

const string marked = "a";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("Set QUIZTIME_PG to an empty PostgreSQL 16 database.");
await using (var setup = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options))
{
    await setup.Database.EnsureCreatedAsync();
    await setup.Database.ExecuteSqlRawAsync("""
        INSERT INTO "Orders" ("CustomerId") SELECT 7 FROM generate_series(1, 200);
        INSERT INTO "Orders" ("CustomerId") SELECT 8 FROM generate_series(1, 20);
        INSERT INTO "OrderLine" ("OrderId", "Sku", "Quantity")
        SELECT o."Id", 'SKU-' || g, 1 FROM "Orders" AS o CROSS JOIN generate_series(1, 50) AS g;
        INSERT INTO "Payment" ("OrderId", "Amount")
        SELECT o."Id", 10 FROM "Orders" AS o CROSS JOIN generate_series(1, 4) AS g;
        """);
}

var recorder = new CommandRecorder();
await using var db = new ShopContext(
    new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).AddInterceptors(recorder).Options);
var customerId = 7;

// --- snippet statements ---
var orders = await db.Orders
    .Where(o => o.CustomerId == customerId)
    .Include(o => o.Lines)
    .Include(o => o.Payments)
    .ToListAsync();
// --- end snippet statements ---

var rows = 0;
await using (var connection = new NpgsqlConnection(connectionString))
{
    await connection.OpenAsync();
    foreach (var (text, parameters) in recorder.Commands)
    {
        await using var command = new NpgsqlCommand(text, connection);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            rows++;
    }
}

var commands = recorder.Commands.Count;
var loaded = orders.Count == 200 && orders.All(o => o.Lines.Count == 50 && o.Payments.Count == 4);
var options = new Dictionary<string, bool>
{
    ["a"] = loaded && commands == 1 && rows == 200 * 50 * 4,
    ["b"] = loaded && commands == 3 && rows == 200 + 200 * 50 + 200 * 4,
    ["c"] = loaded && commands == 1 + 2 * 200,
    ["d"] = loaded && commands == 1 && rows == 200 * (50 + 4),
};

var observed = $"{commands} command(s) returned {rows} rows; {orders.Count} orders loaded";
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();
if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ef-loading-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ef-loading-001: {observed}; only option {marked} matches");
return 0;

class CommandRecorder : DbCommandInterceptor
{
    public List<(string Text, List<(string Name, object? Value)> Parameters)> Commands { get; } = [];

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Commands.Add((command.CommandText,
            command.Parameters.Cast<DbParameter>().Select(p => (p.ParameterName, (object?)p.Value)).ToList()));
        return ValueTask.FromResult(result);
    }
}

// --- snippet types ---
class Order
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public List<OrderLine> Lines { get; } = [];
    public List<Payment> Payments { get; } = [];
}

class OrderLine
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public string Sku { get; set; } = "";
    public int Quantity { get; set; }
}

class Payment
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public decimal Amount { get; set; }
}

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}
