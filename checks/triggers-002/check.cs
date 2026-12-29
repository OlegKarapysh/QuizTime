#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for triggers-002 (marked answer: d).
// Changes a price with EF Core on PostgreSQL 16: without a trigger, with the question's trigger, and with the same
// trigger that returns NEW. The question's trigger must give the quoted exception and leave the old price, although
// the audit table has a row. With RETURN NEW everything else about the trigger is the same, and saving must work.

using Microsoft.EntityFrameworkCore;

const string marked = "d";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

const string code = """
CREATE FUNCTION audit_product() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    INSERT INTO product_audit (product_id, old_price, new_price)
    VALUES (OLD.id, OLD.price, NEW.price);
    RETURN NULL;
END $$;

CREATE TRIGGER product_audit BEFORE UPDATE ON products
    FOR EACH ROW EXECUTE FUNCTION audit_product();
""";
await using (var setup = new ShopContext(connectionString))
{
    await setup.Database.ExecuteSqlRawAsync("""
        CREATE TABLE products (id int PRIMARY KEY, price numeric(10,2) NOT NULL);
        CREATE TABLE product_audit (product_id int NOT NULL, old_price numeric(10,2) NOT NULL, new_price numeric(10,2) NOT NULL);
        INSERT INTO products VALUES (7, 100);
        """);
}

var without = await SaveAsync(110);
await ExecuteAsync(code);
var question = await SaveAsync(120);
await ExecuteAsync("DELETE FROM product_audit");
await ExecuteAsync(code.Replace("CREATE FUNCTION", "CREATE OR REPLACE FUNCTION").Replace("CREATE TRIGGER", "CREATE OR REPLACE TRIGGER")
    .Replace("RETURN NULL", "RETURN NEW"));
var returnsNew = await SaveAsync(130);

var controls = code.Contains("RETURN NULL") && without == "saved, price 110, audit rows 0"
    && question.StartsWith("DbUpdateConcurrencyException: The database operation was expected to affect 1 row(s), but actually affected 0 row(s)");
var observed = $"without the trigger: {without}; with it: {question}; the same trigger with RETURN NEW: {returnsNew}";
var options = new Dictionary<string, bool>
{
    // The three wrong options need the version with RETURN NEW to fail too: it still inserts last, makes a new row
    // version and writes to a table that isn't in the model.
    ["a"] = returnsNew.StartsWith("Db"),
    ["b"] = returnsNew.StartsWith("Db"),
    ["c"] = returnsNew.StartsWith("Db"),
    ["d"] = question.EndsWith("price 110, audit rows 1") && returnsNew == "saved, price 130, audit rows 1",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL triggers-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS triggers-002: {observed}; only option {marked} matches");
return 0;

async Task<string> SaveAsync(decimal price)
{
    var result = "saved";
    await using (var db = new ShopContext(connectionString))
    {
        var product = await db.Products.SingleAsync(p => p.Id == 7);
        product.Price = price;
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException exception)
        {
            result = $"{exception.GetType().Name}: {exception.Message.Split(';')[0]}";
        }
    }

    await using var after = new ShopContext(connectionString);
    var stored = (await after.Products.SingleAsync(p => p.Id == 7)).Price;
    var audit = await after.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM product_audit").SingleAsync();
    return $"{result}, price {stored:0}, audit rows {audit}";
}

async Task ExecuteAsync(string sql)
{
    await using var db = new ShopContext(connectionString);
    await db.Database.ExecuteSqlRawAsync(sql);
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
    });
}

class Product
{
    public int Id { get; set; }
    public decimal Price { get; set; }
}
