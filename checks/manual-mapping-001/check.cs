#:package Microsoft.EntityFrameworkCore.Sqlite@10.0.16
#:property PublishAot=false

// Check for manual-mapping-001 (marked answer: b).
// Runs the question's query on SQLite and keeps the SQL. The names must be missing and the SQL must not contain the
// customers table. The controls show why: the same mapping written inside Select or passed as an expression reads the
// names, and so does the question's method after Include or when the context already has the customers. Option a needs
// the names to be missing without `?.` too, option c needs a query that tracks nothing, and option d needs a name that
// appears when the property is read later.

using System.Linq.Expressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

const string marked = "b";

await using var connection = new SqliteConnection("Data Source=:memory:");
await connection.OpenAsync();
var log = new List<string>();
await using (var setup = CreateContext())
{
    await setup.Database.EnsureCreatedAsync();
    setup.Orders.Add(new Order { Customer = new Customer { Name = "Ada" } });
    await setup.SaveChangesAsync();
}

string? questionName;
bool questionJoins;
int questionTracks;
await using (var db = CreateContext())
{
    log.Clear();
#pragma warning disable format
// --- snippet statements ---
var orders = await db.Orders
    .Select(o => OrderMapping.ToDto(o))
    .ToListAsync();
// --- end snippet statements ---
#pragma warning restore format
    questionName = orders.Single().CustomerName;
    questionJoins = log.Single().Contains("Customer\" AS");
    questionTracks = db.ChangeTracker.Entries<Order>().Count();
}

string? inlineName, expressionName, includeName, loadedName, laterName;
bool withoutConditionalFails;
await using (var db = CreateContext())
    inlineName = (await db.Orders.Select(o => new OrderDto(o.Id, o.Customer!.Name)).SingleAsync()).CustomerName;
await using (var db = CreateContext())
{
    Expression<Func<Order, OrderDto>> toDto = o => new OrderDto(o.Id, o.Customer!.Name);
    expressionName = (await db.Orders.Select(toDto).SingleAsync()).CustomerName;
}
await using (var db = CreateContext())
    includeName = (await db.Orders.Include(o => o.Customer).Select(o => OrderMapping.ToDto(o)).SingleAsync()).CustomerName;
await using (var db = CreateContext())
{
    await db.Set<Customer>().LoadAsync();
    loadedName = (await db.Orders.Select(o => OrderMapping.ToDto(o)).SingleAsync()).CustomerName;
}
await using (var db = CreateContext())
{
    await db.Orders.Select(o => Probe.Remember(o)).SingleAsync();
    laterName = Probe.Seen!.Customer?.Name;
}
await using (var db = CreateContext())
{
    try
    {
        await db.Orders.Select(o => Probe.NameWithoutConditional(o)).SingleAsync();
        withoutConditionalFails = false;
    }
    catch (NullReferenceException)
    {
        withoutConditionalFails = true;
    }
}

var controls = questionName is null && inlineName == "Ada" && expressionName == "Ada" && includeName == "Ada" && loadedName == "Ada";
var observed = $"with the method: name [{questionName}], customers in the SQL: {questionJoins}, orders tracked: {questionTracks}; inside Select [{inlineName}]; as an expression [{expressionName}]; "
    + $"after Include [{includeName}]; after loading the customers [{loadedName}]; read later [{laterName}]; without ?. a NullReferenceException: {withoutConditionalFails}";
var options = new Dictionary<string, bool>
{
    ["a"] = !withoutConditionalFails,
    ["b"] = !questionJoins,
    ["c"] = questionTracks == 0,
    ["d"] = laterName == "Ada",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL manual-mapping-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS manual-mapping-001: {observed}; only option {marked} matches");
return 0;

ShopDb CreateContext() => new(new DbContextOptionsBuilder<ShopDb>()
    .UseSqlite(connection)
    .LogTo(log.Add, [RelationalEventId.CommandExecuted])
    .Options);

static class Probe
{
    public static Order? Seen { get; private set; }

    public static int Remember(Order order)
    {
        Seen = order;
        return order.Id;
    }

    public static string NameWithoutConditional(Order order) => order.Customer!.Name;
}

class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

class Order
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
}

class Customer
{
    public int Id { get; set; }
    public required string Name { get; set; }
}

// --- snippet types ---
record OrderDto(int Id, string? CustomerName);

static class OrderMapping
{
    public static OrderDto ToDto(Order o) => new(o.Id, o.Customer?.Name);
}
