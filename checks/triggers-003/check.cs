#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for triggers-003 (marked answer: c).
// Changes a price with the question's code on PostgreSQL 16, where a BEFORE UPDATE trigger sets updated_at: the code
// must return the old time while the new one is stored. Then it does the same with each option's change. An option
// matches if the code returns the time that is stored and that time is new. With the marked option, adding a product must
// still store the time that the app has set, because the trigger doesn't run for inserts.

using Microsoft.EntityFrameworkCore;

const string marked = "c";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

const int id = 7;
const decimal price = 120;
var loaded = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
await ExecuteAsync("""
    CREATE TABLE products (id int PRIMARY KEY, price numeric(10,2) NOT NULL, updated_at timestamptz NOT NULL);
    INSERT INTO products VALUES (7, 100, '2026-01-01Z');

    CREATE FUNCTION set_updated_at() RETURNS trigger LANGUAGE plpgsql AS $$
    BEGIN
        NEW.updated_at := now();
        RETURN NEW;
    END $$;
    """);
await UseTriggerAsync("BEFORE");

var today = await RunAsync(new ShopContext(connectionString), TodayAsync);
var results = new Dictionary<string, string>
{
    ["c"] = await RunAsync(new GeneratedShopContext(connectionString), TodayAsync),
    ["b"] = await RunAsync(new ShopContext(connectionString), async db =>
    {
        var product = await ChangeAsync(db);
        await db.SaveChangesAsync();
        product = await db.Products.SingleAsync(p => p.Id == id);
        return product.UpdatedAt;
    }),
    ["d"] = await RunAsync(new ShopContext(connectionString), async db =>
    {
        var product = await ChangeAsync(db);
        product.UpdatedAt = default;
        await db.SaveChangesAsync();
        return product.UpdatedAt;
    }),
};
var reloaded = await RunAsync(new ShopContext(connectionString), async db =>
{
    var product = await ChangeAsync(db);
    await db.SaveChangesAsync();
    await db.Entry(product).ReloadAsync();
    return product.UpdatedAt;
});
string added;
await using (var db = new GeneratedShopContext(connectionString))
{
    db.Products.Add(new Product { Id = 8, Price = price, UpdatedAt = loaded });
    await db.SaveChangesAsync();
}

await using (var db = new ShopContext(connectionString))
    added = (await db.Products.SingleAsync(p => p.Id == 8)).UpdatedAt == loaded ? "the app's time" : "another time";
await UseTriggerAsync("AFTER");
results["a"] = await RunAsync(new ShopContext(connectionString), TodayAsync);

var controls = today == "the old time, stored the new time" && reloaded == "the new time, stored the new time" && added == "the app's time";
var observed = $"the code returns {today}; " + string.Join("; ", results.OrderBy(r => r.Key).Select(r => $"{r.Key}: {r.Value}"))
    + $"; with ReloadAsync: {reloaded}; a new product with c gets {added}";
var options = results.ToDictionary(r => r.Key, r => r.Value == "the new time, stored the new time");
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL triggers-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS triggers-003: {observed}; only option {marked} matches");
return 0;

#pragma warning disable format
async Task<DateTime> TodayAsync(ShopContext db)
{
// --- snippet statements ---
var product = await db.Products.SingleAsync(p => p.Id == id);
product.Price = price;
await db.SaveChangesAsync();

return product.UpdatedAt;
// --- end snippet statements ---
}
#pragma warning restore format

static async Task<Product> ChangeAsync(ShopContext db)
{
    var product = await db.Products.SingleAsync(p => p.Id == id);
    product.Price = price;
    return product;
}

// Puts the old values back, runs one version and compares what it returns and what is stored with the old time.
async Task<string> RunAsync(ShopContext db, Func<ShopContext, Task<DateTime>> version)
{
    await ExecuteAsync("ALTER TABLE products DISABLE TRIGGER USER; UPDATE products SET price = 100, updated_at = '2026-01-01Z'; "
        + "ALTER TABLE products ENABLE TRIGGER USER;");
    await using var _ = db;
    var returned = await version(db);
    await using var after = new ShopContext(connectionString);
    var stored = (await after.Products.SingleAsync(p => p.Id == id)).UpdatedAt;
    return $"{Name(returned)}, stored {Name(stored)}";

    string Name(DateTime time) => time == loaded ? "the old time" : time == default ? "the default" : time == stored ? "the new time" : "another time";
}

Task UseTriggerAsync(string timing) => ExecuteAsync(
    $"CREATE OR REPLACE TRIGGER products_updated {timing} UPDATE ON products FOR EACH ROW EXECUTE FUNCTION set_updated_at()");

async Task ExecuteAsync(string sql)
{
    await using var db = new ShopContext(connectionString);
    await db.Database.ExecuteSqlRawAsync(sql);
}

class GeneratedShopContext(string connectionString) : ShopContext(connectionString)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<Product>().Property(p => p.UpdatedAt).ValueGeneratedOnUpdate();
    }
}

class ShopContext(string connectionString) : DbContext
{
    public DbSet<Product> Products => Set<Product>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseNpgsql(connectionString);

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Product>(product =>
    {
        product.ToTable("products");
        product.Property(p => p.Id).HasColumnName("id");
        product.Property(p => p.Price).HasColumnName("price");
        product.Property(p => p.UpdatedAt).HasColumnName("updated_at");
    });
}

class Product
{
    public int Id { get; set; }
    public decimal Price { get; set; }
    public DateTime UpdatedAt { get; set; }
}
