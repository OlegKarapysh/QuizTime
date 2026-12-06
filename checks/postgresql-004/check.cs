#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.2
#:property PublishAot=false

// Check for postgresql-004 (marked answer: b).
// Runs the question's fragment unchanged with EF Core 10 and Npgsql 10 against the PostgreSQL 16 database in
// QUIZTIME_PG, on a ShopContext built with UseNpgsql and default mappings. If SaveChangesAsync throws, the
// unhandled-exception handler matches the exception against the options; if it saves, the stored DeliverAt
// decides. Passes only if exactly one option matches and it is the marked one. Exit code 0 = pass.

using Microsoft.EntityFrameworkCore;

const string marked = "b";
Exception? thrown = null;
DateTime? stored = null;
DateTime? inSessionZone = null;
var slot = new DateTime(2026, 3, 1, 9, 0, 0, DateTimeKind.Unspecified); // the CSV's 09:00

var options = new Dictionary<string, Func<bool>>
{
    // a: the zone-less value is taken as UTC, so 09:00 UTC is stored.
    ["a"] = () => stored is { } s && s == DateTime.SpecifyKind(slot, DateTimeKind.Utc),
    // b: SaveChangesAsync throws because Npgsql rejects an Unspecified DateTime for timestamptz.
    ["b"] = () => thrown is DbUpdateException { InnerException: ArgumentException inner }
        && inner.Message.Contains("Kind=Unspecified") && inner.Message.Contains("'timestamp with time zone'"),
    // c: the value is read as the machine's local time and converted to UTC.
    ["c"] = () => stored is { } s && s == DateTime.SpecifyKind(slot, DateTimeKind.Local).ToUniversalTime()
        && TimeZoneInfo.Local.GetUtcOffset(slot) != TimeSpan.Zero,
    // d: the value is read in the PostgreSQL session's TimeZone setting.
    ["d"] = () => stored is { } s && s == inSessionZone,
};

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("Set QUIZTIME_PG to an empty PostgreSQL 16 database.");
var contextOptions = new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options;
await using (var setup = new ShopContext(contextOptions))
    await setup.Database.EnsureCreatedAsync();

AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    thrown = e.ExceptionObject as Exception;
    Environment.Exit(Report($"SaveChangesAsync threw {thrown?.GetType().Name}: {thrown?.InnerException?.Message}"));
};

await using var db = new ShopContext(contextOptions);

// --- snippet statements ---
var fields = "1042;2026-03-01 09:00".Split(';');
var order = new Order
{
    Number = int.Parse(fields[0]),
    ImportedAt = DateTime.UtcNow,
    DeliverAt = DateTime.Parse(fields[1]),
};
db.Orders.Add(order);
await db.SaveChangesAsync();
// --- end snippet statements ---

await using (var read = new ShopContext(contextOptions))
{
    stored = (await read.Orders.SingleAsync()).DeliverAt;
    inSessionZone = await read.Database.SqlQueryRaw<DateTime>(
        "SELECT (timestamp '2026-03-01 09:00')::timestamptz AS \"Value\"").SingleAsync();
}

return Report($"saved; stored DeliverAt {stored:O}");

int Report(string observed)
{
    var matching = options.Where(o => o.Value()).Select(o => o.Key).ToArray();
    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL postgresql-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS postgresql-004: {observed}; only option {marked} matches");
    return 0;
}

// --- snippet types ---
class Order
{
    public int Id { get; set; }
    public int Number { get; set; }
    public DateTime ImportedAt { get; set; }
    public DateTime DeliverAt { get; set; }
}

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}
