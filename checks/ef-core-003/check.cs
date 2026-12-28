#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ef-core-003 (marked answer: a).
// Runs the question's context against PostgreSQL 16 (QUIZTIME_PG) with the four orders of the stem. As controls, one
// filter with && and two named filters must both return order 1 only, and turning off just the named SoftDelete filter
// must return orders 1 and 2.

using Microsoft.EntityFrameworkCore;

const string marked = "a";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

string question;
try
{
    await using var db = new ShopContext(Options<ShopContext>()) { TenantId = 1 };
    await db.Database.EnsureCreatedAsync();
    db.Orders.AddRange(
        new Order { Id = 1, TenantId = 1 },
        new Order { Id = 2, TenantId = 1, IsDeleted = true },
        new Order { Id = 3, TenantId = 2 },
        new Order { Id = 4, TenantId = 2, IsDeleted = true });
    await db.SaveChangesAsync();
    db.ChangeTracker.Clear();
    question = Ids(await db.Orders.ToListAsync());
}
catch (InvalidOperationException e)
{
    question = e.GetType().Name;
}

await using var combined = new CombinedContext(Options<CombinedContext>()) { TenantId = 1 };
await using var named = new NamedContext(Options<NamedContext>()) { TenantId = 1 };
var withAnd = Ids(await combined.Orders.ToListAsync());
var withNames = Ids(await named.Orders.ToListAsync());
var withDeleted = Ids(await named.Orders.IgnoreQueryFilters(["SoftDelete"]).ToListAsync());

var observed = $"question [{question}]; one filter with && [{withAnd}], named filters [{withNames}], without SoftDelete [{withDeleted}]";
var controls = (withAnd, withNames, withDeleted) == ("1", "1", "1, 2");
var options = new Dictionary<string, bool>
{
    ["a"] = controls && question == "1, 3",
    ["b"] = controls && question == "1, 2",
    ["c"] = controls && question == "1",
    ["d"] = controls && question == nameof(InvalidOperationException),
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ef-core-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ef-core-003: {observed}; only option {marked} matches");
return 0;

DbContextOptions<T> Options<T>() where T : DbContext => new DbContextOptionsBuilder<T>().UseNpgsql(connectionString).Options;

static string Ids(List<Order> orders) => string.Join(", ", orders.Select(o => o.Id).Order());

class CombinedContext(DbContextOptions<CombinedContext> options) : DbContext(options)
{
    public int TenantId { get; set; }
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder model) =>
        model.Entity<Order>().HasQueryFilter(o => o.TenantId == TenantId && !o.IsDeleted);
}

class NamedContext(DbContextOptions<NamedContext> options) : DbContext(options)
{
    public int TenantId { get; set; }
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Order>().HasQueryFilter("Tenant", o => o.TenantId == TenantId);
        model.Entity<Order>().HasQueryFilter("SoftDelete", o => !o.IsDeleted);
    }
}

// --- snippet types ---
class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public int TenantId { get; set; }
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Order>().HasQueryFilter(o => o.TenantId == TenantId);
        model.Entity<Order>().HasQueryFilter(o => !o.IsDeleted);
    }
}

class Order
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public bool IsDeleted { get; set; }
}
