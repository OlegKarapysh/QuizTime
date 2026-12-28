#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for transactions-003 (marked answer: d).
// Runs the question's method twice at the same time against PostgreSQL 16 (QUIZTIME_PG), each call with its own
// context. An interceptor holds both calls after their SELECT until both have read, so the overlap in the question
// always happens. As a control, the same steps run at REPEATABLE READ: there the second UPDATE must fail with 40001,
// which shows that the calls really overlap.

using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

const string marked = "d";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

await using var setup = NewContext();
await setup.Database.EnsureCreatedAsync();

var question = await SellTwiceAsync(SellOneAsync);
var control = await SellTwiceAsync(SellOneRepeatableReadAsync);

var observed = $"question [{question}], repeatable read [{control}]";
var overlapped = control == "1 orders, stock 4, errors: 40001";
var options = new Dictionary<string, bool>
{
    ["a"] = overlapped && question == "2 orders, stock 3, errors: none",
    ["b"] = overlapped && question == "1 orders, stock 4, errors: 40001",
    ["c"] = overlapped && question == "1 orders, stock 4, errors: DbUpdateConcurrencyException",
    ["d"] = overlapped && question == "2 orders, stock 4, errors: none",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL transactions-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS transactions-003: {observed}; only option {marked} matches");
return 0;

async Task<string> SellTwiceAsync(Func<ShopContext, int, Task> sellOne)
{
    await setup.Orders.ExecuteDeleteAsync();
    await setup.Products.ExecuteDeleteAsync();
    await setup.Database.ExecuteSqlAsync($"""INSERT INTO "Products" ("Id", "Stock") VALUES (7, 5)""");

    var bothRead = new WaitUntilBothRead();
    var errors = await Task.WhenAll(SellAsync(sellOne, bothRead), SellAsync(sellOne, bothRead));

    var orders = await setup.Orders.CountAsync(o => o.ProductId == 7);
    var stock = await setup.Products.Where(p => p.Id == 7).Select(p => p.Stock).SingleAsync();
    var thrown = string.Join(", ", errors.Where(e => e != ""));
    return $"{orders} orders, stock {stock}, errors: {(thrown == "" ? "none" : thrown)}";
}

async Task<string> SellAsync(Func<ShopContext, int, Task> sellOne, WaitUntilBothRead bothRead)
{
    await using var db = NewContext(bothRead);
    try
    {
        await sellOne(db, 7);
        return "";
    }
    catch (DbUpdateConcurrencyException e)
    {
        return e.GetType().Name;
    }
    catch (Exception e) when (e.GetBaseException() is PostgresException postgres)
    {
        return postgres.SqlState;
    }
}

ShopContext NewContext(params IInterceptor[] interceptors) =>
    new(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).AddInterceptors(interceptors).Options);

static async Task SellOneRepeatableReadAsync(ShopContext db, int productId)
{
    await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead);

    var product = await db.Products.SingleAsync(p => p.Id == productId);
    product.Stock -= 1;
    db.Orders.Add(new Order { ProductId = productId });

    await db.SaveChangesAsync();
    await tx.CommitAsync();
}

// --- snippet statements ---
static async Task SellOneAsync(ShopContext db, int productId)
{
    await using var tx = await db.Database.BeginTransactionAsync();

    var product = await db.Products.SingleAsync(p => p.Id == productId);
    product.Stock -= 1;
    db.Orders.Add(new Order { ProductId = productId });

    await db.SaveChangesAsync();
    await tx.CommitAsync();
}
// --- end snippet statements ---

class WaitUntilBothRead : DbCommandInterceptor
{
    private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _reads;

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        if (command.CommandText.StartsWith("SELECT"))
        {
            if (Interlocked.Increment(ref _reads) == 2) _both.SetResult();
            await _both.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        }

        return result;
    }
}

class Product
{
    public int Id { get; set; }
    public int Stock { get; set; }
}

class Order
{
    public int Id { get; set; }
    public int ProductId { get; set; }
}

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();
}
