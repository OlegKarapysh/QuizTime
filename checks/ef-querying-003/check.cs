#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ef-querying-003 (marked answer: d).
// Runs each of the question's queries against PostgreSQL 16 (QUIZTIME_PG) and records its result or the exception. As
// controls, the condition of IsLate written in the query itself, and a method that takes nothing from the row, must run
// and return order 1.

using Microsoft.EntityFrameworkCore;

const string marked = "d";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");
await using var db = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options);
await db.Database.EnsureCreatedAsync();
db.Orders.AddRange(
    new Order { Id = 1, Status = "Open", Due = new DateOnly(2026, 11, 20) },
    new Order { Id = 2, Status = "Open", Due = new DateOnly(2026, 12, 24) },
    new Order { Id = 3, Status = "Closed", Due = new DateOnly(2026, 12, 5) });
await db.SaveChangesAsync();
db.ChangeTracker.Clear();

// --- snippet statements ---
// query 1
Task<List<string>> LabelsAsync() => db.Orders
    .Where(o => o.Status == "Open")
    .Select(o => OrderRules.Label(o.Id, o.Due))
    .ToListAsync();

// query 2
Task<List<Order>> LateAsync() => db.Orders
    .Where(o => OrderRules.IsLate(o.Due))
    .ToListAsync();
// --- end snippet statements ---

var query1 = await RunAsync(async () => Labels(await LabelsAsync()));
var query2 = await RunAsync(async () => Ids(await LateAsync()));

var cutoff = new DateOnly(2026, 12, 1);
var control = Ids(await db.Orders.Where(o => o.Due < cutoff).ToListAsync());
var withoutRow = Ids(await db.Orders.Where(o => o.Due < Dates.Cutoff()).ToListAsync());

const string labelsExpected = "#1, due 2026-11-20 | #2, due 2026-12-24", lateExpected = "1", untranslated = "could not be translated";
var observed = $"query 1 [{query1}], query 2 [{query2}], condition in the query [{control}], method without row values [{withoutRow}]";
var controls = (control, withoutRow) == (lateExpected, lateExpected);
var options = new Dictionary<string, bool>
{
    ["a"] = controls && (query1, query2) == (labelsExpected, lateExpected),
    ["b"] = controls && (query1, query2) == (untranslated, untranslated),
    ["c"] = controls && (query1, query2) == (untranslated, lateExpected),
    ["d"] = controls && (query1, query2) == (labelsExpected, untranslated),
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ef-querying-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ef-querying-003: {observed}; only option {marked} matches");
return 0;

static string Labels(List<string> labels) => string.Join(" | ", labels.Order(StringComparer.Ordinal));

static string Ids(List<Order> orders) => string.Join(", ", orders.Select(o => o.Id).Order());

static async Task<string> RunAsync(Func<Task<string>> query)
{
    try
    {
        return await query();
    }
    catch (InvalidOperationException e) when (e.Message.Contains("could not be translated"))
    {
        return "could not be translated";
    }
}

static class Dates
{
    public static DateOnly Cutoff() => new(2026, 12, 1);
}

class Order
{
    public int Id { get; set; }
    public string Status { get; set; } = "";
    public DateOnly Due { get; set; }
}

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

// --- snippet types ---
static class OrderRules
{
    public static string Label(int id, DateOnly due) => $"#{id}, due {due:yyyy-MM-dd}";
    public static bool IsLate(DateOnly due) => due < new DateOnly(2026, 12, 1);
}
