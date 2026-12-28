#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ef-querying-002 (marked answer: b).
// Runs the question's method and one variant per option against PostgreSQL 16 (QUIZTIME_PG) with 300 orders. Records
// which clauses the SQL has, how many rows were read and whether the result is the 20 newest open orders.

using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

const string marked = "b";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");
var log = new QueryLog();
await using var db = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).AddInterceptors(log).Options);
await db.Database.EnsureCreatedAsync();
db.Orders.AddRange(Enumerable.Range(1, 300).Select(i => new Order
{
    Id = i,
    Status = i % 3 == 0 ? "Open" : "Closed",
    CreatedAt = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(i),
}));
await db.SaveChangesAsync();
var expected = Enumerable.Range(1, 300).Where(i => i % 3 == 0).OrderDescending().Take(20).ToArray();

log.Clear();
// --- snippet statements ---
var newest = Newest(db, o => o.Status == "Open");

static List<Order> Newest(ShopContext db, Func<Order, bool> filter) =>
    db.Orders
        .Where(filter)
        .OrderByDescending(o => o.CreatedAt)
        .Take(20)
        .ToList();
// --- end snippet statements ---

var question = Describe(newest);
var a = Describe(WithAsQueryable(db, o => o.Status == "Open"));
var b = Describe(WithExpression(db, o => o.Status == "Open"));
var c = Describe(WithNoTracking(db, o => o.Status == "Open"));
var d = Describe(WithTakeFirst(db, o => o.Status == "Open"));

var observed = $"question [{question}], a [{a}], b [{b}], c [{c}], d [{d}]";
const string onServer = "WHERE ORDER BY LIMIT, 20 rows, right";
var bug = question == "no clauses, 300 rows, right";
var options = new Dictionary<string, bool>
{
    ["a"] = bug && a == onServer,
    ["b"] = bug && b == onServer,
    ["c"] = bug && c == onServer,
    ["d"] = bug && d == onServer,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ef-querying-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ef-querying-002: {observed}; only option {marked} matches");
return 0;

string Describe(List<Order> orders)
{
    var clauses = string.Join(" ", new[] { "WHERE", "ORDER BY", "LIMIT" }.Where(log.Sql.Contains));
    var result = $"{(clauses == "" ? "no clauses" : clauses)}, {log.Rows} rows, {(orders.Select(o => o.Id).SequenceEqual(expected) ? "right" : "wrong")}";
    log.Clear();
    return result;
}

static List<Order> WithAsQueryable(ShopContext db, Func<Order, bool> filter) =>
    db.Orders.Where(filter).AsQueryable().OrderByDescending(o => o.CreatedAt).Take(20).ToList();

static List<Order> WithExpression(ShopContext db, Expression<Func<Order, bool>> filter) =>
    db.Orders.Where(filter).OrderByDescending(o => o.CreatedAt).Take(20).ToList();

static List<Order> WithNoTracking(ShopContext db, Func<Order, bool> filter) =>
    db.Orders.AsNoTracking().Where(filter).OrderByDescending(o => o.CreatedAt).Take(20).ToList();

static List<Order> WithTakeFirst(ShopContext db, Func<Order, bool> filter) =>
    db.Orders.Take(20).Where(filter).OrderByDescending(o => o.CreatedAt).ToList();

class QueryLog : DbCommandInterceptor
{
    public string Sql { get; private set; } = "";

    public int Rows { get; private set; }

    public void Clear() => (Sql, Rows) = ("", 0);

    public override InterceptionResult DataReaderClosing(
        DbCommand command, DataReaderClosingEventData eventData, InterceptionResult result)
    {
        Sql += command.CommandText;
        Rows += eventData.ReadCount - 1; // the last read finds no row
        return result;
    }
}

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
