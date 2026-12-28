#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for transactions-002 (marked answer: b).
// Runs the question's block and one variant per option against PostgreSQL 16 (QUIZTIME_PG) with EnableRetryOnFailure.
// Each variant runs three times: normally, with a payment that fails for good, and with a connection that drops once
// at the payment. An option is right if it leaves 1 order and 1 payment, then none of both, then 1 and 1. As a control,
// option b with a reused context must store the payment twice after the lost connection.
// The question's block runs last: it throws, and the handler for unhandled exceptions decides.

using System.Data.Common;
using System.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

const string marked = "b";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");
var faults = new PaymentFaults();
var contextOptions = new DbContextOptionsBuilder<ShopContext>()
    .UseNpgsql(connectionString, o => o.EnableRetryOnFailure())
    .AddInterceptors(faults)
    .Options;

await using (var setup = new ShopContext(contextOptions))
{
    await setup.Database.EnsureCreatedAsync();
}

var number = 2000;
var a = await RunAsync(async (db, order) =>
{
    var strategy = db.Database.CreateExecutionStrategy();
    await using var tx = await db.Database.BeginTransactionAsync();
    db.Orders.Add(new Order { Number = order });
    await strategy.ExecuteAsync(() => db.SaveChangesAsync());
    db.Payments.Add(new Payment { OrderNumber = order, Amount = 25m });
    await strategy.ExecuteAsync(() => db.SaveChangesAsync());
    await tx.CommitAsync();
});
var b = await RunAsync(async (db, order) =>
{
    var strategy = db.Database.CreateExecutionStrategy();
    await strategy.ExecuteAsync(async () =>
    {
        await using var fresh = new ShopContext(contextOptions);
        await using var tx = await fresh.Database.BeginTransactionAsync();
        await SaveBothAsync(fresh, order);
        await tx.CommitAsync();
    });
});
var reused = await RunAsync(async (db, order) =>
{
    var strategy = db.Database.CreateExecutionStrategy();
    await strategy.ExecuteAsync(async () =>
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await SaveBothAsync(db, order);
        await tx.CommitAsync();
    });
});
var c = await RunAsync(SaveBothAsync);
var d = await RunAsync(async (db, order) =>
{
    using var scope = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);
    await SaveBothAsync(db, order);
    scope.Complete();
});

AppDomain.CurrentDomain.UnhandledException += (_, e) => Environment.Exit(Report(
    e.ExceptionObject is InvalidOperationException ex && ex.Message.Contains("does not support user-initiated transactions") ? "refused" : "another error"));

await using var db = new ShopContext(contextOptions);

// --- snippet statements ---
await using var tx = await db.Database.BeginTransactionAsync();

db.Orders.Add(new Order { Number = 1042 });
await db.SaveChangesAsync();

db.Payments.Add(new Payment { OrderNumber = 1042, Amount = 25m });
await db.SaveChangesAsync();

await tx.CommitAsync();
// --- end snippet statements ---

return Report("no error");

int Report(string question)
{
    var observed = $"question {question}; orders/payments after a normal run, a failed payment and a lost connection: a {a}, b {b}, c {c}, d {d}; b with a reused context {reused}";
    const string atomic = "1/1 0/0 1/1";
    var options = new Dictionary<string, bool>
    {
        ["a"] = question == "refused" && a == atomic,
        ["b"] = question == "refused" && b == atomic && reused == "1/1 0/0 1/2",
        ["c"] = question == "refused" && c == atomic,
        ["d"] = question == "refused" && d == atomic,
    };
    var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL transactions-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS transactions-002: {observed}; only option {marked} matches");
    return 0;
}

async Task<string> RunAsync(Func<ShopContext, int, Task> checkout)
{
    var results = new List<string>();
    foreach (var (fault, times) in new (Exception?, int)[]
    {
        (null, 0),
        (new InvalidOperationException("The payment is refused."), int.MaxValue),
        (new NpgsqlException("The connection was lost.", new TimeoutException()), 1),
    })
    {
        var order = ++number;
        (faults.Fault, faults.Times) = (fault, times);
        await using (var db = new ShopContext(contextOptions))
        {
            try
            {
                await checkout(db, order);
            }
            catch (Exception ex) when (ex is InvalidOperationException or DbUpdateException)
            {
                // The rows left behind show what the failure did.
            }
        }

        await using var verify = new ShopContext(contextOptions);
        results.Add($"{await verify.Orders.CountAsync(o => o.Number == order)}/{await verify.Payments.CountAsync(p => p.OrderNumber == order)}");
    }

    return string.Join(" ", results);
}

static async Task SaveBothAsync(ShopContext db, int order)
{
    db.Orders.Add(new Order { Number = order });
    await db.SaveChangesAsync();
    db.Payments.Add(new Payment { OrderNumber = order, Amount = 25m });
    await db.SaveChangesAsync();
}

class PaymentFaults : DbCommandInterceptor
{
    public Exception? Fault { get; set; }

    public int Times { get; set; }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (Fault is not null && Times > 0 && command.CommandText.Contains("INSERT INTO \"Payments\""))
        {
            Times--;
            throw Fault;
        }

        return ValueTask.FromResult(result);
    }
}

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
