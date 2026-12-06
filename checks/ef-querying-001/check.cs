#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.2
#:property PublishAot=false

// Check for ef-querying-001 (marked answer: a).
// Seeds 50 open and 10 shipped orders in the PostgreSQL 16 database in QUIZTIME_PG, runs the question's code
// unchanged on EF Core 10 and Npgsql 10, and records every command EF Core sends and counts the orders it loads.
// Each option makes a claim about the WHERE, ORDER BY and LIMIT in the one SELECT; a also says every open order
// is loaded. Passes only if exactly one option matches and it is the marked one. Exit code 0 = pass.

using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

const string marked = "a";
const int openOrders = 50;

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("Set QUIZTIME_PG to an empty PostgreSQL 16 database.");
await using (var setup = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options))
{
    await setup.Database.EnsureCreatedAsync();
    await setup.Database.ExecuteSqlRawAsync("""
        INSERT INTO "Orders" ("Status", "CreatedAt")
        SELECT CASE WHEN g <= 50 THEN 'Open' ELSE 'Shipped' END, timestamptz '2026-03-01 00:00:00+00' + g * interval '1 hour'
        FROM generate_series(1, 60) AS g
        """);
}

var recorder = new CommandRecorder();
await using var db = new ShopContext(
    new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).AddInterceptors(recorder).Options);

// --- snippet statements ---
var latest = OpenOrders(db)
    .OrderByDescending(o => o.CreatedAt)
    .Take(20)
    .ToList();

static IEnumerable<Order> OpenOrders(ShopContext db) =>
    db.Orders.Where(o => o.Status == "Open");
// --- end snippet statements ---

var tracked = db.ChangeTracker.Entries<Order>().Count();
var sql = recorder.Commands is [var only] ? only : "";
var filters = sql.Contains("WHERE o.\"Status\" = 'Open'");
var sorts = sql.Contains("ORDER BY");
var limits = sql.Contains("LIMIT");

var options = new Dictionary<string, bool>
{
    ["a"] = filters && !sorts && !limits && tracked == openOrders,
    ["b"] = filters && sorts && limits,
    ["c"] = sql.Length > 0 && !filters,
    ["d"] = filters && sorts && !limits,
};

var observed = $"{recorder.Commands.Count} command(s), {tracked} orders loaded and tracked, {latest.Count} kept; SQL: {sql.ReplaceLineEndings(" ")}";
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();
if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ef-querying-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ef-querying-001: {observed}; only option {marked} matches");
return 0;

class CommandRecorder : DbCommandInterceptor
{
    public List<string> Commands { get; } = [];

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Commands.Add(command.CommandText);
        return result;
    }
}

// --- snippet types ---
class Order
{
    public int Id { get; set; }
    public string Status { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}
