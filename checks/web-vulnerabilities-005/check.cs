#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for web-vulnerabilities-005 (marked answer: c).
// Runs the question's query unchanged against PostgreSQL 16 (QUIZTIME_PG) with term = "mug" on the table the stem
// describes, and records the SQL text EF Core sends. Passes only if exactly one option matches: rows found, whether the
// text of term is in the SQL.
// It also asserts what the explanation says: a product whose name contains "@p0" is found, so PostgreSQL searches for
// the parameter's name; FromSqlRaw with the same interpolated string finds both mugs and is injectable; and the
// suggested fix, a pattern in a hole of its own, finds both mugs and treats an injection attempt as text.

using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

const string marked = "c";
const string attack = "x%' OR '1%'='1";
string[] bothMugs = ["Mug rack", "Travel mug"];

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

var sent = new List<string>();
await using var db = new ShopDb(new DbContextOptionsBuilder<ShopDb>()
    .UseNpgsql(connectionString)
    .AddInterceptors(new CommandRecorder(sent))
    .Options);

await db.Database.ExecuteSqlRawAsync("""
    CREATE TABLE products (id int PRIMARY KEY, name text NOT NULL);
    INSERT INTO products VALUES (1, 'Travel mug'), (2, 'Mug rack'), (3, 'Plate');
    """);

var term = "mug";
sent.Clear();

// --- snippet statements ---
var products = await db.Products
    .FromSql($"SELECT * FROM products WHERE name ILIKE '%{term}%'")
    .ToListAsync();
// --- end snippet statements ---

var found = Names(products);
var sql = string.Join(" ", sent.Select(text => text.Trim()));
var pasted = sql.Contains("mug", StringComparison.Ordinal);
var options = new Dictionary<string, bool>
{
    ["a"] = found.SequenceEqual(bothMugs) && !pasted,
    ["b"] = found.SequenceEqual(bothMugs) && pasted,
    ["c"] = found.Length == 0 && sql.Contains("'%@p0%'", StringComparison.Ordinal),
    // d needs an exception, which would have ended the program before this point.
    ["d"] = false,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

var problems = new List<string>();
if ((await RawAsync("mug")) is var raw && !raw.SequenceEqual(bothMugs)) problems.Add($"FromSqlRaw found [{string.Join(", ", raw)}]");
if ((await RawAsync(attack)) is var rawAttack && rawAttack.Length != 3) problems.Add($"FromSqlRaw wasn't injectable: [{string.Join(", ", rawAttack)}]");
if ((await FixedAsync("mug")) is var fix && !fix.SequenceEqual(bothMugs)) problems.Add($"the fix found [{string.Join(", ", fix)}]");
if ((await FixedAsync(attack)) is var fixAttack && fixAttack.Length != 0) problems.Add($"the fix was injectable: [{string.Join(", ", fixAttack)}]");
await db.Database.ExecuteSqlRawAsync("INSERT INTO products VALUES (4, 'Label @p0')");
if ((await RepeatAsync("mug")) is var literal && !literal.SequenceEqual(["Label @p0"])) problems.Add($"with 'Label @p0' in the table the query found [{string.Join(", ", literal)}]");

var observed = $"found [{string.Join(", ", found)}], sent \"{sql}\"";
if (matching is not [marked] || problems.Count > 0)
{
    Console.Error.WriteLine($"FAIL web-vulnerabilities-005: {observed}; problems [{string.Join("; ", problems)}]; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS web-vulnerabilities-005: {observed}; only option {marked} matches; FromSqlRaw finds both mugs and is injectable; a pattern in its own hole finds both and is not");
return 0;

// The question's query again, for the control.
async Task<string[]> RepeatAsync(string value) =>
    Names(await db.Products.FromSql($"SELECT * FROM products WHERE name ILIKE '%{value}%'").ToListAsync());

async Task<string[]> RawAsync(string value)
{
#pragma warning disable EF1002 // Injectable on purpose: this is what the explanation warns about.
    return Names(await db.Products.FromSqlRaw($"SELECT * FROM products WHERE name ILIKE '%{value}%'").ToListAsync());
#pragma warning restore EF1002
}

async Task<string[]> FixedAsync(string value)
{
    var pattern = $"%{value}%";
    return Names(await db.Products.FromSql($"SELECT * FROM products WHERE name ILIKE {pattern}").ToListAsync());
}

static string[] Names(List<Product> products) => products.Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();

sealed class CommandRecorder(List<string> sent) : DbCommandInterceptor
{
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        sent.Add(command.CommandText);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }
}

sealed class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

sealed class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Product>(product =>
        {
            product.ToTable("products");
            product.Property(p => p.Id).HasColumnName("id");
            product.Property(p => p.Name).HasColumnName("name");
        });
}
