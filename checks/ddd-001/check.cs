#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ddd-001 (marked answer: d). Needs PostgreSQL (QUIZTIME_PG).
// Two requests add 5 items each to an order that has 4. An interceptor holds back both saves until both have read the
// order. As in the question, both must be saved. In a control, the save also changes a column of the order. Options a
// and b need that control to be saved twice as well, option c needs the version to stay the same there, and option d
// needs the question's save to send only an INSERT and to leave the version alone while the control ends in a conflict.

using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

const string marked = "d";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")!;
await using (var setup = CreateContext([], null))
{
    await setup.Database.EnsureCreatedAsync();
    foreach (var _ in Enumerable.Range(1, 2))
    {
        var newOrder = new Order();
        newOrder.AddLine(1, 4);
        setup.Orders.Add(newOrder);
    }

    await setup.SaveChangesAsync();
}

var question = await AddFromTwoRequestsAsync(1, changeOrder: false);
var control = await AddFromTwoRequestsAsync(2, changeOrder: true);

var controls = question.Saved == 2 && question.Items == 14;
var observed = $"two requests that add 5 to 4 items: {question.Saved} saved, {question.Items} items, only INSERT sent: {question.OnlyInsert}, "
    + $"version unchanged: {question.SameVersion}; when the order's row changes too: {control.Saved} saved, {control.Items} items, version unchanged: {control.SameVersion}";
var options = new Dictionary<string, bool>
{
    ["a"] = control.Saved == 2,
    ["b"] = control.Saved == 2,
    ["c"] = control.SameVersion,
    ["d"] = question is { OnlyInsert: true, SameVersion: true } && control is { Saved: 1, Items: 9 },
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ddd-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ddd-001: {observed}; only option {marked} matches");
return 0;

async Task<(int Saved, int Items, bool OnlyInsert, bool SameVersion)> AddFromTwoRequestsAsync(int id, bool changeOrder)
{
    var before = await ReadAsync(id);
    var log = new List<string>();
    var bothHaveRead = new BothHaveRead(changeOrder);
    var saved = await Task.WhenAll(AddLineAsync(2), AddLineAsync(3));
    var after = await ReadAsync(id);
    var changes = log.Where(sql => !sql.Contains("SELECT o")).ToArray();
    return (saved.Count(s => s), after.Lines.Sum(l => l.Quantity), changes.All(sql => sql.Contains("INSERT INTO") && !sql.Contains("UPDATE")), before.Version == after.Version);

    async Task<bool> AddLineAsync(int productId)
    {
        const int quantity = 5;
        await using var db = CreateContext(log, bothHaveRead);
        try
        {
#pragma warning disable format
// --- snippet statements ---
var order = await db.Orders.Include(o => o.Lines).SingleAsync(o => o.Id == id);
order.AddLine(productId, quantity);
await db.SaveChangesAsync();
// --- end snippet statements ---
#pragma warning restore format
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }
}

async Task<Order> ReadAsync(int id)
{
    await using var db = CreateContext([], null);
    return await db.Orders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == id);
}

ShopDb CreateContext(List<string> log, IInterceptor? interceptor)
{
    var options = new DbContextOptionsBuilder<ShopDb>().UseNpgsql(connectionString).LogTo(Write, [RelationalEventId.CommandExecuted]);
    if (interceptor is not null) options.AddInterceptors(interceptor);
    return new ShopDb(options.Options);

    void Write(string line)
    {
        lock (log) log.Add(line);
    }
}

class BothHaveRead(bool changeOrder) : SaveChangesInterceptor
{
    private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _count;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (changeOrder) eventData.Context!.ChangeTracker.Entries<Order>().Single().Property("Note").CurrentValue = "changed";
        if (Interlocked.Increment(ref _count) == 2) _both.SetResult();
        await _both.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        return result;
    }
}

class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Order>().Property<string>("Note").HasDefaultValue("");
}

class OrderLine
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public int Quantity { get; set; }
}

// --- snippet types ---
class Order
{
    public int Id { get; set; }

    [Timestamp]
    public uint Version { get; set; }

    public List<OrderLine> Lines { get; } = [];

    public void AddLine(int productId, int quantity)
    {
        if (Lines.Sum(l => l.Quantity) + quantity > 10)
            throw new InvalidOperationException("An order has at most 10 items.");
        Lines.Add(new OrderLine { ProductId = productId, Quantity = quantity });
    }
}
