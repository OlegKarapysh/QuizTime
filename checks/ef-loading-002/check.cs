#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ef-loading-002 (marked answer: a).
// Fills PostgreSQL 16 (QUIZTIME_PG) with the order from the stem plus a second order, runs the question's statements
// unchanged and captures each command they send. Then it sends every captured command again and counts the rows that
// PostgreSQL returns. The first two commands belong to `lines` and `payments`, all later ones to `split`.

using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

const string marked = "a";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");
var plain = new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options;
await using (var setup = new ShopContext(plain))
{
    await setup.Database.EnsureCreatedAsync();
    setup.Orders.AddRange(NewOrder(42), NewOrder(43));
    await setup.SaveChangesAsync();
}

var sent = new SentCommands();
await using var db = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).AddInterceptors(sent).Options);

// --- snippet statements ---
var lines = db.Orders.Include(o => o.Lines).ThenInclude(l => l.Serials);
var payments = lines.Include(o => o.Payments);
var split = payments.AsSplitQuery();

await lines.SingleAsync(o => o.Id == 42);
await payments.SingleAsync(o => o.Id == 42);
await split.SingleAsync(o => o.Id == 42);
// --- end snippet statements ---

await using var dataSource = NpgsqlDataSource.Create(connectionString);
var rows = new List<int>();
foreach (var sql in sent.Sql)
{
    await using var command = dataSource.CreateCommand(sql);
    await using var reader = await command.ExecuteReaderAsync();
    var count = 0;
    while (await reader.ReadAsync())
    {
        count++;
    }

    rows.Add(count);
}

var (first, second, third) = (rows[0], rows[1], rows.Skip(2).Sum());
var observed = $"{first}, {second} and {string.Join(" + ", rows.Skip(2))} = {third} rows";
var options = new Dictionary<string, bool>
{
    ["a"] = (first, second, third) == (150, 600, 205),
    ["b"] = (first, second, third) == (150, 154, 155),
    ["c"] = (first, second, third) == (200, 800, 800),
    ["d"] = (first, second, third) == (200, 204, 205),
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ef-loading-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ef-loading-002: {observed}; only option {marked} matches");
return 0;

static Order NewOrder(int id) => new()
{
    Id = id,
    Lines = [.. Enumerable.Range(1, 50).Select(_ => new OrderLine { Serials = [new(), new(), new()] })],
    Payments = [new(), new(), new(), new()],
};

class SentCommands : DbCommandInterceptor
{
    public List<string> Sql { get; } = [];

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Sql.Add(command.CommandText);
        return ValueTask.FromResult(result);
    }
}

class Order
{
    public int Id { get; set; }
    public List<OrderLine> Lines { get; set; } = [];
    public List<Payment> Payments { get; set; } = [];
}

class OrderLine
{
    public int Id { get; set; }
    public List<Serial> Serials { get; set; } = [];
}

class Serial
{
    public int Id { get; set; }
}

class Payment
{
    public int Id { get; set; }
}

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}
