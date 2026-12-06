#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ef-core-001 (marked answer: c).
// Runs the question's CustomerSummary unchanged against PostgreSQL 16 (QUIZTIME_PG) on one ShopContext and
// records how LoadAsync(7) ends: the returned summary, or the exception's type and message. It passes only if
// exactly one option matches that outcome and it is the marked one.
// A connection interceptor delays every connection open by 200 ms, so the customer query is certainly still
// running when the orders query starts; without it the overlap is the connection's network round trips.

using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

const string marked = "c";
const string secondOperation = "A second operation was started on this context instance before a previous operation completed.";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");
var contextOptions = new DbContextOptionsBuilder<ShopContext>()
    .UseNpgsql(connectionString)
    .AddInterceptors(new SlowOpen())
    .Options;

await using (var setup = new ShopContext(contextOptions))
{
    await setup.Database.EnsureCreatedAsync();
    setup.Customers.Add(new Customer { Id = 7, Name = "Ada" });
    setup.Orders.AddRange(new Order { Id = 1, CustomerId = 7 }, new Order { Id = 2, CustomerId = 7 });
    await setup.SaveChangesAsync();
}

// The context isn't disposed: the customer query may still be running after LoadAsync throws.
var db = new ShopContext(contextOptions);
string? summary = null;
Exception? thrown = null;
try
{
    summary = await new CustomerSummary(db).LoadAsync(7);
}
catch (Exception e)
{
    thrown = e;
}

var observed = thrown is null ? $"returned \"{summary}\"" : $"threw {thrown.GetType().Name}: {thrown.Message}";
var options = new Dictionary<string, bool>
{
    // a and b differ only in how the queries would have run; both need LoadAsync to return the summary.
    ["a"] = summary == "Ada: 2 orders",
    ["b"] = summary == "Ada: 2 orders",
    ["c"] = thrown?.GetType() == typeof(InvalidOperationException) && thrown.Message.StartsWith(secondOperation, StringComparison.Ordinal),
    ["d"] = thrown is NpgsqlOperationInProgressException,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ef-core-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ef-core-001: LoadAsync(7) threw {thrown!.GetType().Name} (\"{secondOperation}\"), only option {marked} matches");
return 0;

class SlowOpen : DbConnectionInterceptor
{
    public override async ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        await Task.Delay(200, cancellationToken);
        return result;
    }
}

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
}

class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

class Order
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
}

// --- snippet types ---
class CustomerSummary(ShopContext db)
{
    public async Task<string> LoadAsync(int customerId)
    {
        // Start both queries first so they overlap.
        var customerTask = db.Customers.SingleAsync(c => c.Id == customerId);
        var ordersTask = db.Orders.Where(o => o.CustomerId == customerId).ToListAsync();

        await Task.WhenAll(customerTask, ordersTask);

        return $"{customerTask.Result.Name}: {ordersTask.Result.Count} orders";
    }
}
