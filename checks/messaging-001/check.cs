#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false
#:package Microsoft.Extensions.Caching.Memory@10.0.16

// Check for messaging-001 (marked answer: a).
// Lets instances of the service handle one message with PostgreSQL 16 and a small broker that repeats it until it's
// acknowledged. The first instance stops before its first step or before its second one, and a new instance takes
// over. The question's handler must reduce the stock twice then. An option matches if the stock is reduced exactly
// once in both cases.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Npgsql;

const string marked = "a";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

await using (var setup = NewContext())
{
    await setup.Database.EnsureCreatedAsync();
}

// Each version of the handler, with a new cache for each instance of the service.
var versions = new Dictionary<string, Func<OrderPlaced, StockContext, Broker, IMemoryCache, Task>>
{
    ["a"] = async (message, db, broker, _) =>
    {
        var product = await db.Products.SingleAsync(p => p.Id == message.ProductId);
        db.HandledMessages.Add(new HandledMessage { Id = message.Id });
        product.Stock -= message.Quantity;
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A repeat: the change is stored already.
        }

        await broker.AcknowledgeAsync(message);
    },
    ["c"] = async (message, db, broker, _) =>
    {
        await broker.AcknowledgeAsync(message);
        await ReduceAsync(message, db);
    },
    ["b"] = async (message, db, broker, cache) =>
    {
        if (!cache.TryGetValue(message.Id, out bool _))
        {
            await ReduceAsync(message, db);
            cache.Set(message.Id, true);
        }

        await broker.AcknowledgeAsync(message);
    },
    ["d"] = async (message, db, broker, _) =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        await ReduceAsync(message, db);
        await transaction.CommitAsync();
        await broker.AcknowledgeAsync(message);
    },
};

var calm = await RunAsync((message, db, broker, _) => HandleAsync(message, db, broker), stopBefore: 0);
var today = await RunAsync((message, db, broker, _) => HandleAsync(message, db, broker), stopBefore: 2);
var results = new Dictionary<string, (int First, int Second)>();
foreach (var (option, version) in versions) results[option] = (await RunAsync(version, stopBefore: 1), await RunAsync(version, stopBefore: 2));

var controls = calm == 97 && today == 94;
var observed = $"stock after an order of 3 out of 100: {calm}, and {today} if the instance stops between saving and acknowledging; "
    + "if it stops before its first or before its second step: "
    + string.Join(", ", results.OrderBy(r => r.Key).Select(r => $"{r.Key} {r.Value.First} and {r.Value.Second}"));
var options = results.ToDictionary(r => r.Key, r => r.Value == (97, 97));
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL messaging-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS messaging-001: {observed}; only option {marked} matches");
return 0;

// The broker delivers one message to an instance of the service. Saving and acknowledging are its two steps. The instance
// stops before the given one (0 for never), and as long as the message isn't acknowledged, a new instance gets it again.
async Task<int> RunAsync(Func<OrderPlaced, StockContext, Broker, IMemoryCache, Task> handler, int stopBefore)
{
    await using (var db = NewContext())
    {
        await db.Products.ExecuteDeleteAsync();
        await db.HandledMessages.ExecuteDeleteAsync();
        db.Products.Add(new Product { Id = 7, Stock = 100 });
        await db.SaveChangesAsync();
    }

    var broker = new Broker { Waiting = new OrderPlaced(Guid.NewGuid(), 7, 3) };
    for (var instance = 1; broker.Waiting is { } message && instance <= 5; instance++)
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var steps = new Steps { StopBefore = instance == 1 ? stopBefore : 0 };
        broker.Steps = steps;
        await using var db = NewContext(steps);
        try
        {
            await handler(message, db, broker, cache);
        }
        catch (StoppedException)
        {
        }
    }

    await using var after = NewContext();
    return (await after.Products.SingleAsync(p => p.Id == 7)).Stock;
}

static async Task ReduceAsync(OrderPlaced message, StockContext db)
{
    var product = await db.Products.SingleAsync(p => p.Id == message.ProductId);
    product.Stock -= message.Quantity;
    await db.SaveChangesAsync();
}

StockContext NewContext(Steps? steps = null) => new(connectionString, steps);

// --- snippet statements ---
static async Task HandleAsync(OrderPlaced message, StockContext db, Broker broker)
{
    var product = await db.Products.SingleAsync(p => p.Id == message.ProductId);
    product.Stock -= message.Quantity;
    await db.SaveChangesAsync();

    await broker.AcknowledgeAsync(message);
}
// --- end snippet statements ---

record OrderPlaced(Guid Id, int ProductId, int Quantity);

class StoppedException : Exception;

// Counts the steps of an instance and stops it before the given one.
class Steps
{
    private int _count;

    public int StopBefore { get; init; }

    public void Next()
    {
        if (++_count == StopBefore) throw new StoppedException();
    }
}

class Broker
{
    public OrderPlaced? Waiting { get; set; }
    public Steps? Steps { get; set; }

    public Task AcknowledgeAsync(OrderPlaced message)
    {
        Steps?.Next();
        Waiting = null;
        return Task.CompletedTask;
    }
}

class StockContext(string connectionString, Steps? steps) : DbContext
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<HandledMessage> HandledMessages => Set<HandledMessage>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseNpgsql(connectionString);

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        steps?.Next();
        return base.SaveChangesAsync(cancellationToken);
    }
}

class Product
{
    public int Id { get; set; }
    public int Stock { get; set; }
}

class HandledMessage
{
    public Guid Id { get; set; }
}
