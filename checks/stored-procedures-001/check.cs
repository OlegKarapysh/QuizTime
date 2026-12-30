#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for stored-procedures-001 (marked answer: b).
// Creates a procedure that moves orders in batches of 10 with a COMMIT after each, and runs the question's code,
// which must fail with the quoted error and move nothing. The same call without the transaction must work, parameter
// included, which rules out a and d. Inside a transaction it must also fail without a parameter, and with SECURITY
// DEFINER (c).

using Microsoft.EntityFrameworkCore;
using Npgsql;

const string marked = "b";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

await using (var setup = new ShopContext(connectionString))
{
    await setup.Database.EnsureCreatedAsync();
    await setup.Database.ExecuteSqlRawAsync("""
        CREATE TABLE orders (id int PRIMARY KEY, created_at timestamptz NOT NULL);
        CREATE TABLE orders_archive (LIKE orders);
        INSERT INTO orders SELECT i, '2025-01-01Z' FROM generate_series(1, 25) i;

        CREATE PROCEDURE archive_orders(before timestamptz) LANGUAGE plpgsql AS $$
        BEGIN
            LOOP
                WITH moved AS (
                    DELETE FROM orders WHERE id IN (SELECT id FROM orders WHERE created_at < before LIMIT 10)
                    RETURNING *)
                INSERT INTO orders_archive SELECT * FROM moved;
                EXIT WHEN NOT FOUND;
                COMMIT;
            END LOOP;
        END $$;
        """);
}

var before = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
var today = await TryAsync(TodayAsync);
var leftToday = await CountOrdersAsync();

// The same call without the transaction, then with SECURITY DEFINER inside the transaction and without a parameter inside it.
var alone = await TryAsync(db => db.Database.ExecuteSqlAsync($"CALL archive_orders({before})"));
var leftAlone = await CountOrdersAsync();
var noParameter = await TryAsync(async db =>
{
    await RefillAsync(db);
    await using var transaction = await db.Database.BeginTransactionAsync();
    await db.Database.ExecuteSqlRawAsync("CALL archive_orders('2026-01-01Z')");
});
var definer = await TryAsync(async db =>
{
    await db.Database.ExecuteSqlRawAsync("ALTER PROCEDURE archive_orders SECURITY DEFINER");
    await using var transaction = await db.Database.BeginTransactionAsync();
    await db.Database.ExecuteSqlAsync($"CALL archive_orders({before})");
});

const string failure = "2D000: invalid transaction termination";
var controls = today == failure && leftToday == 25;
var observed = $"today: {today}, {leftToday} of 25 orders left; without the transaction: {alone}, {leftAlone} left; "
    + $"in the transaction without a parameter: {noParameter}; with SECURITY DEFINER: {definer}";
var options = new Dictionary<string, bool>
{
    ["a"] = alone != "works",
    ["b"] = alone == "works" && leftAlone == 0 && noParameter == failure,
    ["c"] = definer == "works",
    ["d"] = alone != "works" || noParameter == "works",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL stored-procedures-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS stored-procedures-001: {observed}; only option {marked} matches");
return 0;

#pragma warning disable format
async Task TodayAsync(ShopContext db)
{
// --- snippet statements ---
await using var transaction = await db.Database.BeginTransactionAsync();

await db.Database.ExecuteSqlAsync($"CALL archive_orders({before})");
db.JobRuns.Add(new JobRun { Name = "archive" });
await db.SaveChangesAsync();

await transaction.CommitAsync();
// --- end snippet statements ---
}
#pragma warning restore format

async Task<string> TryAsync(Func<ShopContext, Task> action)
{
    await using var db = new ShopContext(connectionString);
    try
    {
        await action(db);
        return "works";
    }
    catch (PostgresException exception)
    {
        return $"{exception.SqlState}: {exception.MessageText}";
    }
}

async Task<int> CountOrdersAsync()
{
    await using var db = new ShopContext(connectionString);
    return await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM orders").SingleAsync();
}

static Task RefillAsync(ShopContext db) =>
    db.Database.ExecuteSqlRawAsync("INSERT INTO orders SELECT i, '2025-01-01Z' FROM generate_series(1, 25) i");

class ShopContext(string connectionString) : DbContext
{
    public DbSet<JobRun> JobRuns => Set<JobRun>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseNpgsql(connectionString);
}

class JobRun
{
    public int Id { get; set; }
    public required string Name { get; set; }
}
