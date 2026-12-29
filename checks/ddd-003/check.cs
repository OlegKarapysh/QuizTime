#:package Microsoft.EntityFrameworkCore.Sqlite@10.0.16
#:property PublishAot=false

// Check for ddd-003 (marked answer: b).
// Places two orders with one number, once with the question's SaveChangesAsync and once with each option's change. The
// second save fails on the unique index. An option matches if exactly one mail goes out: for the order that was saved
// and not for the other one. With the question's code there must be two mails for one order.

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

const string marked = "b";

var question = await PlaceTwoOrdersAsync("question");
var results = new Dictionary<string, string>();
foreach (var option in new[] { "a", "b", "c", "d" }) results[option] = await PlaceTwoOrdersAsync(option);

var controls = question == "1 saved, 2 mails";
var observed = $"the question's code: {question}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));
var matching = results.Where(r => controls && r.Value == "1 saved, 1 mails").Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ddd-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ddd-003: {observed}; only option {marked} matches");
return 0;

async Task<string> PlaceTwoOrdersAsync(string option)
{
    await using var connection = new SqliteConnection("Data Source=:memory:");
    await connection.OpenAsync();
    var dispatcher = new Dispatcher();
    var options = new DbContextOptionsBuilder<ShopDb>().UseSqlite(connection).Options;
    await using (var setup = CreateContext()) await setup.Database.EnsureCreatedAsync();

    foreach (var _ in Enumerable.Range(1, 2))
    {
        await using var db = CreateContext();
        var order = new Order("2026-0042", raiseInConstructor: option == "a");
        if (option != "a") order.Place();
        db.Orders.Add(order);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
        }
    }

    // In option d nobody waits for the mails, so wait here until the last one is out.
    await dispatcher.AllSentAsync();
    await using var result = CreateContext();
    return $"{await result.Orders.CountAsync()} saved, {dispatcher.Mails} mails";

    ShopDb CreateContext() => option switch
    {
        "b" => new SaveFirstDb(options, dispatcher),
        "c" => new TransactionDb(options, dispatcher),
        "d" => new NoAwaitDb(options, dispatcher),
        _ => new QuestionDb(options, dispatcher),
    };
}

record OrderPlaced(string Number);

class Dispatcher
{
    private readonly List<Task> _sending = [];
    private int _mails;

    public int Mails => _mails;

    public Task DispatchAsync(object domainEvent, CancellationToken cancellationToken)
    {
        var sending = SendAsync();
        _sending.Add(sending);
        return sending;
    }

    public Task AllSentAsync() => Task.WhenAll(_sending);

    private async Task SendAsync()
    {
        await Task.Yield();
        Interlocked.Increment(ref _mails);
    }
}

class Order
{
    private Order() => Number = "";

    public Order(string number, bool raiseInConstructor)
    {
        Number = number;
        if (raiseInConstructor) Place();
    }

    public int Id { get; private set; }
    public string Number { get; private set; }

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public List<object> Events { get; } = [];

    public void Place() => Events.Add(new OrderPlaced(Number));
}

abstract class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Order>().HasIndex(o => o.Number).IsUnique();

    // Returns the events of the tracked entities and removes them from there.
    protected List<object> TakeDomainEvents() => [.. ChangeTracker.Entries<Order>().SelectMany(entry =>
    {
        object[] events = [.. entry.Entity.Events];
        entry.Entity.Events.Clear();
        return events;
    })];
}

class QuestionDb(DbContextOptions<ShopDb> options, Dispatcher dispatcher) : ShopDb(options)
{
#pragma warning disable format
// --- snippet statements ---
public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
{
    foreach (var domainEvent in TakeDomainEvents())
        await dispatcher.DispatchAsync(domainEvent, cancellationToken);

    return await base.SaveChangesAsync(cancellationToken);
}
// --- end snippet statements ---
#pragma warning restore format
}

class SaveFirstDb(DbContextOptions<ShopDb> options, Dispatcher dispatcher) : ShopDb(options)
{
    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var domainEvents = TakeDomainEvents();
        var rows = await base.SaveChangesAsync(cancellationToken);
        foreach (var domainEvent in domainEvents) await dispatcher.DispatchAsync(domainEvent, cancellationToken);
        return rows;
    }
}

class TransactionDb(DbContextOptions<ShopDb> options, Dispatcher dispatcher) : ShopDb(options)
{
    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await using var transaction = await Database.BeginTransactionAsync(cancellationToken);
        foreach (var domainEvent in TakeDomainEvents()) await dispatcher.DispatchAsync(domainEvent, cancellationToken);
        var rows = await base.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return rows;
    }
}

class NoAwaitDb(DbContextOptions<ShopDb> options, Dispatcher dispatcher) : ShopDb(options)
{
    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var domainEvent in TakeDomainEvents()) _ = dispatcher.DispatchAsync(domainEvent, cancellationToken);
        return await base.SaveChangesAsync(cancellationToken);
    }
}
