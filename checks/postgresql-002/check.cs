#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.2
#:property PublishAot=false

// Check for postgresql-002 (marked answer: c).
// Runs the question's fragment unchanged with EF Core 10 and Npgsql 10 against the PostgreSQL 16 database in
// QUIZTIME_PG, on a ShopContext built with UseNpgsql and default mappings. If SaveChangesAsync throws, the
// unhandled-exception handler matches the exception against the options; if it saves, the stored value and the
// column type decide. Passes only if exactly one option matches and it is the marked one. Exit code 0 = pass.

using Microsoft.EntityFrameworkCore;

const string marked = "c";
Exception? thrown = null;
DateTime? stored = null;
string? columnType = null;
DateTime placedAt = default;

var options = new Dictionary<string, Func<bool>>
{
    // a: converted to UTC first, so the stored instant equals the local time's instant.
    ["a"] = () => stored is { } s && Micros(s) == Micros(placedAt.ToUniversalTime()),
    // b: the wall-clock reading is stored as if it were UTC (off by the machine's offset).
    ["b"] = () => stored is { } s && Micros(s) == Micros(DateTime.SpecifyKind(placedAt, DateTimeKind.Utc))
        && TimeZoneInfo.Local.GetUtcOffset(placedAt) != TimeSpan.Zero,
    // c: SaveChangesAsync throws because Npgsql rejects a Local DateTime for timestamptz.
    ["c"] = () => thrown is DbUpdateException { InnerException: ArgumentException inner }
        && inner.Message.Contains("Kind=Local") && inner.Message.Contains("'timestamp with time zone'"),
    // d: saved into a timestamp without time zone column.
    ["d"] = () => stored is not null && columnType == "timestamp without time zone",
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
var order = new Order { Number = 1042, PlacedAt = DateTime.Now };
db.Orders.Add(order);
await db.SaveChangesAsync();
// --- end snippet statements ---

placedAt = order.PlacedAt;
await using (var read = new ShopContext(contextOptions))
{
    stored = (await read.Orders.SingleAsync()).PlacedAt;
    columnType = await read.Database.SqlQueryRaw<string>(
        "SELECT data_type AS \"Value\" FROM information_schema.columns WHERE table_name = 'Orders' AND column_name = 'PlacedAt'")
        .SingleAsync();
}

return Report($"saved; stored {stored:O}, column {columnType}, local {placedAt:O}");

int Report(string observed)
{
    var matching = options.Where(o => o.Value()).Select(o => o.Key).ToArray();
    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL postgresql-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS postgresql-002: {observed}; only option {marked} matches");
    return 0;
}

static long Micros(DateTime value) => value.ToUniversalTime().Ticks / 10;

// --- snippet types ---
class Order
{
    public int Id { get; set; }
    public int Number { get; set; }
    public DateTime PlacedAt { get; set; }
}

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}
