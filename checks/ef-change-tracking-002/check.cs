#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ef-change-tracking-002 (marked answer: a).
// Runs the question's statements unchanged against PostgreSQL 16 (QUIZTIME_PG) with one ShopContext. It captures
// what they print, every command sent, and row 42 afterwards, and passes only if exactly one option matches and it
// is the marked one. Option a also needs the UPDATE sent by SaveChanges to set only "Note".

using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

const string marked = "a";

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

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
var order = await db.Orders.SingleAsync(o => o.Id == 42);

await db.Orders
    .Where(o => o.Id == 42)
    .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, "Shipped"));

Console.WriteLine(order.Status);

order.Note = "Gift wrap";
await db.SaveChangesAsync();
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = captured.ToString().Trim();

await using var verify = new ShopContext(plain);
var row = await verify.Orders.AsNoTracking().SingleAsync(o => o.Id == 42);
var commands = sent.Select(sql => string.Join(" ", sql.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))).ToList();
var saveChangesUpdate = commands.LastOrDefault() ?? "";
var observed = $"printed \"{printed}\"; row 42 is ({row.Status}, {row.Note ?? "NULL"}); commands [{string.Join(" | ", commands)}]";

var options = new Dictionary<string, bool>
{
    ["a"] = printed == "New" && row is { Status: "Shipped", Note: "Gift wrap" }
        && saveChangesUpdate == "UPDATE \"Orders\" SET \"Note\" = @p0 WHERE \"Id\" = @p1;",
    ["b"] = printed == "Shipped" && row is { Status: "Shipped", Note: "Gift wrap" },
    ["c"] = printed == "New" && row is { Status: "New", Note: "Gift wrap" },
    ["d"] = printed == "New" && row is { Status: "Shipped", Note: null },
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ef-change-tracking-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ef-change-tracking-002: {observed}; only option {marked} matches");
return 0;

class Capture(List<string> sent) : DbCommandInterceptor
{
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        sent.Add(command.CommandText);
        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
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
class Order
{
    public int Id { get; set; }
    public string Status { get; set; } = "";
    public string? Note { get; set; }
}
