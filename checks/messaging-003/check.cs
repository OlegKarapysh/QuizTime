#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for messaging-003 (marked answer: c).
// Runs the question's code and each option's version on PostgreSQL 16, once for every step before which the service
// can stop: saving, publishing and committing. After a stop, a new instance publishes what it finds in the outbox.
// The question's code must leave an order that is stored but not announced. An option matches if the stored order and
// the announced one are the same after every stop.

using Microsoft.EntityFrameworkCore;

const string marked = "c";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

await using (var setup = NewContext(new Steps()))
{
    await setup.Database.EnsureCreatedAsync();
}

var versions = new Dictionary<string, Func<ShopContext, Broker, Order, Task>>
{
    ["c"] = async (db, broker, order) =>
    {
        db.Orders.Add(order);
        db.Outbox.Add(new OutboxMessage { OrderKey = order.Key });
        await db.SaveChangesAsync();
        await PublishOutboxAsync(db, broker);
    },
    ["a"] = async (db, broker, order) =>
    {
        await broker.PublishAsync(new OrderPlaced(order.Key));
        db.Orders.Add(order);
        await db.SaveChangesAsync();
    },
    ["d"] = async (db, broker, order) =>
    {
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        while (true)
        {
            try
            {
                await broker.PublishAsync(new OrderPlaced(order.Key));
                return;
            }
            catch (TimeoutException)
            {
                await Task.Delay(10);
            }
        }
    },
    ["b"] = async (db, broker, order) =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        await broker.PublishAsync(new OrderPlaced(order.Key));
        db.Steps.Next();
        await transaction.CommitAsync();
    },
};

var today = await RunAsync(SaveAndPublishAsync);
var results = new Dictionary<string, string>();
foreach (var (option, version) in versions) results[option] = await RunAsync(version);

var controls = today == "stored but not announced";
var observed = $"with a stop at every possible step: today {today}; "
    + string.Join("; ", results.OrderBy(r => r.Key).Select(r => $"{r.Key} {r.Value}"));
var options = results.ToDictionary(r => r.Key, r => r.Value == "always consistent");
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL messaging-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS messaging-003: {observed}; only option {marked} matches");
return 0;

// Runs a version once for every step at which the service can stop. After each stop a new instance starts, and its worker
// publishes what is in the outbox, if anything. Then the stored orders and the announced ones are compared.
async Task<string> RunAsync(Func<ShopContext, Broker, Order, Task> version)
{
    var problems = new SortedSet<string>();
    for (var stopBefore = 1; stopBefore <= 5; stopBefore++)
    {
        var broker = new Broker();
        var order = new Order { Key = Guid.NewGuid() };
        var steps = new Steps { StopBefore = stopBefore };
        broker.Steps = steps;
        await using (var db = NewContext(steps))
        {
            try
            {
                await version(db, broker, order);
            }
            catch (StoppedException)
            {
            }
        }

        broker.Steps = new Steps();
        await using var restarted = NewContext(broker.Steps);
        await PublishOutboxAsync(restarted, broker);
        var stored = await restarted.Orders.AnyAsync(o => o.Key == order.Key);
        var announced = broker.Accepted.Contains(new OrderPlaced(order.Key));
        if (stored && !announced) problems.Add("stored but not announced");
        if (announced && !stored) problems.Add("announced but not stored");
    }

    return problems.Count == 0 ? "always consistent" : string.Join(", ", problems);
}

static async Task PublishOutboxAsync(ShopContext db, Broker broker)
{
    foreach (var row in await db.Outbox.Where(m => !m.Sent).ToListAsync())
    {
        await broker.PublishAsync(new OrderPlaced(row.OrderKey));
        row.Sent = true;
        await db.SaveChangesAsync();
    }
}

#pragma warning disable format
static async Task SaveAndPublishAsync(ShopContext db, Broker broker, Order order)
{
// --- snippet statements ---
db.Orders.Add(order);
await db.SaveChangesAsync();

await broker.PublishAsync(new OrderPlaced(order.Key));
// --- end snippet statements ---
}
#pragma warning restore format

ShopContext NewContext(Steps steps) => new(connectionString, steps);

record OrderPlaced(Guid OrderKey);

class StoppedException : Exception;

// Counts the steps with an effect and stops the service before the given one.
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
    public HashSet<OrderPlaced> Accepted { get; } = [];
    public Steps Steps { get; set; } = new();

    public Task PublishAsync(OrderPlaced message)
    {
        Steps.Next();
        Accepted.Add(message);
        return Task.CompletedTask;
    }
}

class ShopContext(string connectionString, Steps steps) : DbContext
{
    public Steps Steps => steps;
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseNpgsql(connectionString);

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        steps.Next();
        return base.SaveChangesAsync(cancellationToken);
    }
}

class Order
{
    public int Id { get; set; }
    public Guid Key { get; set; }
}

class OutboxMessage
{
    public int Id { get; set; }
    public Guid OrderKey { get; set; }
    public bool Sent { get; set; }
}
