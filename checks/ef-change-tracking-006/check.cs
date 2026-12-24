#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ef-change-tracking-006 (marked answer: b).
// Seeds product 7 (Mug, stock 12) in PostgreSQL 16 (QUIZTIME_PG) and runs the question's statements unchanged on a fresh
// ShopContext. SellAsync subtracts the quantity in the database through its own context. It captures the commands db
// sends and reads row 7 afterwards, and passes only if exactly one option matches and it is the marked one.
// A control does the same rename on a tracked product, without AsNoTracking and Update, and must end with a stock of 9.

using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

const string marked = "b";
const string updateAll = "UPDATE \"Products\" SET \"Name\" = @p0, \"Stock\" = @p1 WHERE \"Id\" = @p2;";
const string updateName = "UPDATE \"Products\" SET \"Name\" = @p0 WHERE \"Id\" = @p1;";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");
var plain = new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options;

await using (var setup = new ShopContext(plain))
{
    await setup.Database.EnsureCreatedAsync();
    setup.Products.Add(new Product { Id = 7, Name = "Mug", Stock = 12 });
    await setup.SaveChangesAsync();
}

var sent = new List<string>();
await using var db = CreateContext(sent);

// --- snippet statements ---
var product = await db.Products.AsNoTracking().SingleAsync(p => p.Id == 7);

await SellAsync(productId: 7, quantity: 3);

product.Name = "Travel mug";
db.Products.Update(product);
await db.SaveChangesAsync();
// --- end snippet statements ---

var row = await ReadAsync();
var updates = Updates(sent);

// Control: the same steps on a tracked product, from the same starting row.
await using (var reset = new ShopContext(plain))
    await reset.Products.ExecuteUpdateAsync(s => s.SetProperty(p => p.Name, "Mug").SetProperty(p => p.Stock, 12));
var controlSent = new List<string>();
await using (var tracked = CreateContext(controlSent))
{
    var loaded = await tracked.Products.SingleAsync(p => p.Id == 7);
    await SellAsync(productId: 7, quantity: 3);
    loaded.Name = "Travel mug";
    await tracked.SaveChangesAsync();
}

var controlRow = await ReadAsync();
var controlHolds = controlRow is { Name: "Travel mug", Stock: 9 } && Updates(controlSent) is [updateName];

var options = new Dictionary<string, bool>
{
    ["a"] = row is { Name: "Travel mug", Stock: 9 },
    ["b"] = row is { Name: "Travel mug", Stock: 12 } && updates is [updateAll],
    ["c"] = row is { Name: "Mug", Stock: 9 },
    // d needs an exception, which would have ended the program before this point.
    ["d"] = false,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();
var observed = $"row 7 is ({row.Name}, {row.Stock}), sent [{string.Join(" | ", updates)}]; tracked control: ({controlRow.Name}, {controlRow.Stock}), sent [{string.Join(" | ", Updates(controlSent))}]";

if (matching is not [marked] || !controlHolds)
{
    Console.Error.WriteLine($"FAIL ef-change-tracking-006: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ef-change-tracking-006: {observed}; only option {marked} matches");
return 0;

async Task SellAsync(int productId, int quantity)
{
    await using var other = new ShopContext(plain);
    await other.Products.Where(p => p.Id == productId).ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, p => p.Stock - quantity));
}

async Task<Product> ReadAsync()
{
    await using var verify = new ShopContext(plain);
    return await verify.Products.AsNoTracking().SingleAsync(p => p.Id == 7);
}

ShopContext CreateContext(List<string> commands) =>
    new(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).AddInterceptors(new Capture(commands)).Options);

static string[] Updates(List<string> commands) => commands
    .Select(sql => string.Join(" ", sql.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
    .Where(sql => !sql.StartsWith("SELECT", StringComparison.Ordinal))
    .ToArray();

sealed class Capture(List<string> sent) : DbCommandInterceptor
{
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        sent.Add(command.CommandText);
        return ValueTask.FromResult(result);
    }
}

sealed class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
}

// --- snippet types ---
class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Stock { get; set; }
}
