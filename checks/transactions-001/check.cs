#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for transactions-001 (marked answer: c).
// Runs the question's fragment unchanged with EF Core 10 and Npgsql 10 against the PostgreSQL 16 database in
// QUIZTIME_PG, on a ShopContext built with UseNpgsql(..., o => o.EnableRetryOnFailure()). Options a and b say both
// rows commit; c says the first SaveChangesAsync throws InvalidOperationException and nothing commits; d says
// BeginTransactionAsync throws it, before any SaveChangesAsync starts. An
// exception escaping the fragment is judged in the unhandled-exception handler, which also counts the saved rows
// and how many SaveChangesAsync calls started. Passes only if exactly one option matches and it is the marked one.

using Microsoft.EntityFrameworkCore;

const string marked = "c";
Exception? thrown = null;
var savesStarted = 0;
var rows = 0;

var options = new Dictionary<string, Func<bool>>
{
    ["a"] = () => thrown is null && rows == 2,
    ["b"] = () => thrown is null && rows == 2,
    ["c"] = () => thrown is InvalidOperationException e
        && e.Message.Contains("does not support user-initiated transactions") && savesStarted == 1 && rows == 0,
    ["d"] = () => thrown is InvalidOperationException && savesStarted == 0 && rows == 0,
};

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("Set QUIZTIME_PG to an empty PostgreSQL 16 database.");
var contextOptions = new DbContextOptionsBuilder<ShopContext>()
    .UseNpgsql(connectionString, o => o.EnableRetryOnFailure())
    .Options;
await using (var setup = new ShopContext(contextOptions))
    await setup.Database.EnsureCreatedAsync();

AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    thrown = e.ExceptionObject as Exception;
    rows = CountRows();
    Environment.Exit(Report($"SaveChangesAsync call {savesStarted} threw {thrown?.GetType().Name}: {thrown?.Message}; {rows} rows saved"));
};

await using var db = new ShopContext(contextOptions);
db.SavingChanges += (_, _) => savesStarted++;

// --- snippet statements ---
await using var tx = await db.Database.BeginTransactionAsync();

db.Orders.Add(new Order { Number = 1042 });
await db.SaveChangesAsync();

db.Payments.Add(new Payment { OrderNumber = 1042, Amount = 25m });
await db.SaveChangesAsync();

await tx.CommitAsync();
// --- end snippet statements ---

rows = CountRows();
return Report($"no exception; {rows} rows saved");

int CountRows()
{
    using var read = new ShopContext(contextOptions);
    return read.Orders.Count() + read.Payments.Count();
}

int Report(string observed)
{
    var matching = options.Where(o => o.Value()).Select(o => o.Key).ToArray();
    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL transactions-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS transactions-001: {observed}; only option {marked} matches");
    return 0;
}

// --- snippet types ---
class Order
{
    public int Id { get; set; }
    public int Number { get; set; }
}

class Payment
{
    public int Id { get; set; }
    public int OrderNumber { get; set; }
    public decimal Amount { get; set; }
}

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<Payment> Payments => Set<Payment>();
}
