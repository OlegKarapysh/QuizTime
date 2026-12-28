#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ef-loading-003 (marked answer: a).
// Runs the question's fragment against PostgreSQL 16 (QUIZTIME_PG) with order 42 and its two lines, and captures what
// it prints. As controls, the first sum must be 150 with Include, and also without it when the lines are already
// tracked by the context. An exception in the fragment, as in option d, ends the check without a PASS line.

using Microsoft.EntityFrameworkCore;

const string marked = "a";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");
await using (var setup = NewContext())
{
    await setup.Database.EnsureCreatedAsync();
    setup.Orders.Add(new Order { Id = 42, Lines = { new() { Price = 50, Quantity = 2 }, new() { Price = 25, Quantity = 2 } } });
    await setup.SaveChangesAsync();
}

await using var db = NewContext();
var output = new StringWriter();
var console = Console.Out;
Console.SetOut(output);

// --- snippet statements ---
var order = await db.Orders.SingleAsync(o => o.Id == 42);
var first = order.Lines.Sum(l => l.Price * l.Quantity);

var second = await db.Orders
    .Where(o => o.Id == 42)
    .Select(o => o.Lines.Sum(l => l.Price * l.Quantity))
    .SingleAsync();

Console.WriteLine($"{first:0} and {second:0}");
// --- end snippet statements ---

Console.SetOut(console);
var printed = output.ToString().Trim();

await using var including = NewContext();
var included = (await including.Orders.Include(o => o.Lines).SingleAsync(o => o.Id == 42)).Lines.Sum(l => l.Price * l.Quantity);
await using var tracking = NewContext();
await tracking.Set<OrderLine>().ToListAsync();
var tracked = (await tracking.Orders.SingleAsync(o => o.Id == 42)).Lines.Sum(l => l.Price * l.Quantity);

var observed = $"prints [{printed}]; with Include {included:0}, with tracked lines {tracked:0}";
var controls = (included, tracked) == (150m, 150m);
var options = new Dictionary<string, bool>
{
    ["a"] = controls && printed == "0 and 150",
    ["b"] = controls && printed == "150 and 150",
    ["c"] = controls && printed == "0 and 0",
    ["d"] = controls && printed == "",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ef-loading-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ef-loading-003: {observed}; only option {marked} matches");
return 0;

ShopContext NewContext() => new(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options);

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

// --- snippet types ---
class Order
{
    public int Id { get; set; }
    public List<OrderLine> Lines { get; } = [];
}

class OrderLine
{
    public int Id { get; set; }
    public decimal Price { get; set; }
    public int Quantity { get; set; }
}
