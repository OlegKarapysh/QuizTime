#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for messaging-002 (marked answer: a).
// Runs the question's code on PostgreSQL 16 with a broker that delivers the message at once. The invoice service then
// asks for the order with a new context on another connection: it must get 404 while the message arrives and 200
// after the commit. For d the order would have to be missing in the order service's own transaction, too. b needs a
// second message, and c fails because a new context has nothing cached.

using Microsoft.EntityFrameworkCore;

const string marked = "a";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

await using (var setup = NewContext())
{
    await setup.Database.EnsureCreatedAsync();
}

// The broker hands the message over at once, and the invoice service asks for the order right away, with a new context.
var answers = new List<string>();
var insideAnswer = "";
var order = new Order { Total = 50 };
await using var db = NewContext();
var broker = new Broker
{
    Deliver = async message =>
    {
        answers.Add(await AskAsync(message.OrderId));
        // The order service's own transaction, asked with SQL.
        insideAnswer = $"{await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM \"Orders\" WHERE \"Id\" = {message.OrderId}").SingleAsync()} row";
    },
};

await PlaceAsync();
answers.Add(await AskAsync(order.Id));

// The same with the message after the commit.
var later = new Order { Total = 60 };
await using (var other = NewContext())
{
    await using var transaction = await other.Database.BeginTransactionAsync();
    other.Orders.Add(later);
    await other.SaveChangesAsync();
    await transaction.CommitAsync();
    answers.Add(await AskAsync(later.Id));
}

var controls = answers[1] == "200" && broker.Published.Count == 1;
var observed = $"the invoice service gets {answers[0]} when the message arrives and {answers[1]} after the commit; the order service's own "
    + $"transaction has {insideAnswer} with the id of the message; with the message after the commit the answer is {answers[2]}";
var options = new Dictionary<string, bool>
{
    ["a"] = answers[0] == "404" && insideAnswer == "1 row" && answers[2] == "200",
    ["d"] = insideAnswer != "1 row",
    // There's only one message, and each question uses a new context.
    ["b"] = broker.Published.Count > 1,
    ["c"] = answers[0] == "200",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL messaging-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS messaging-002: {observed}; only option {marked} matches");
return 0;

#pragma warning disable format
async Task PlaceAsync()
{
// --- snippet statements ---
await using var transaction = await db.Database.BeginTransactionAsync();

db.Orders.Add(order);
await db.SaveChangesAsync();
await broker.PublishAsync(new OrderPlaced(order.Id));

await transaction.CommitAsync();
// --- end snippet statements ---
}
#pragma warning restore format

async Task<string> AskAsync(int id)
{
    await using var reader = NewContext();
    return await reader.Orders.AnyAsync(o => o.Id == id) ? "200" : "404";
}

ShopContext NewContext() => new(connectionString);

record OrderPlaced(int OrderId);

class Broker
{
    public List<OrderPlaced> Published { get; } = [];
    public required Func<OrderPlaced, Task> Deliver { get; init; }

    public async Task PublishAsync(OrderPlaced message)
    {
        Published.Add(message);
        await Deliver(message);
    }
}

class ShopContext(string connectionString) : DbContext
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseNpgsql(connectionString);
}

class Order
{
    public int Id { get; set; }
    public decimal Total { get; set; }
}
