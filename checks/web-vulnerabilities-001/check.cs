#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for web-vulnerabilities-001 (marked answer: a).
// Runs the question's four queries unchanged against PostgreSQL 16 (QUIZTIME_PG) with an attacker's email,
// x' OR '1'='1, on a customers table where no row has that email. A command interceptor records the SQL text
// EF Core sends. A query counts as injectable when the payload appears in the SQL text and the query returns rows
// (the OR made the WHERE true). It also records how query 4 fails (PostgreSQL 42804, a text parameter used as the
// WHERE condition). Each option names a set of injectable queries; the check passes only if exactly the marked
// option names the observed set.

using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

var options = new Dictionary<string, string>
{
    ["a"] = "1",
    ["b"] = "1, 3",
    ["c"] = "1, 4",
    ["d"] = "1, 3, 4",
};
const string marked = "a";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

var sent = new List<string>();
await using var db = new ShopDb(new DbContextOptionsBuilder<ShopDb>()
    .UseNpgsql(connectionString)
    .AddInterceptors(new CommandRecorder(sent))
    .Options);

await db.Database.ExecuteSqlRawAsync("""
    CREATE TABLE customers (id int PRIMARY KEY, email text NOT NULL);
    INSERT INTO customers VALUES (1, 'ann@example.com'), (2, 'bob@example.com'), (3, 'eve@example.com');
    """);

var email = "x' OR '1'='1";

// --- snippet statements ---
// 1
var q1 = db.Customers.FromSqlRaw(
    $"SELECT * FROM customers WHERE email = '{email}'");

// 2
var q2 = db.Customers.FromSql(
    $"SELECT * FROM customers WHERE email = {email}");

// 3
var q3 = db.Customers.FromSqlRaw(
    "SELECT * FROM customers WHERE email = {0}", email);

// 4
var filter = $"email = '{email}'";
var q4 = db.Customers.FromSql(
    $"SELECT * FROM customers WHERE {filter}");
// --- end snippet statements ---

var injectable = new List<string>();
var observed = new List<string>();
foreach (var (label, query) in new[] { ("1", q1), ("2", q2), ("3", q3), ("4", q4) })
{
    sent.Clear();
    string outcome;
    var rows = 0;
    try
    {
        rows = (await query.ToListAsync()).Count;
        outcome = $"{rows} rows";
    }
    catch (PostgresException e)
    {
        outcome = $"error {e.SqlState}";
    }

    var sql = string.Join(" ", sent).ReplaceLineEndings(" ");
    if (sql.Contains(email) && rows > 0) injectable.Add(label);
    observed.Add($"{label}: {outcome}, sent \"{sql}\"");
}

var observedSet = string.Join(", ", injectable);
var matching = options.Where(o => o.Value == observedSet).Select(o => o.Key).ToArray();
if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL web-vulnerabilities-001: injectable [{observedSet}] ({string.Join("; ", observed)}); matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS web-vulnerabilities-001: injectable [{observedSet}] ({string.Join("; ", observed)}), only option {marked} matches");
return 0;

sealed class CommandRecorder(List<string> sent) : DbCommandInterceptor
{
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        sent.Add(command.CommandText);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }
}

sealed class Customer
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
}

sealed class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Customer>(customer =>
        {
            customer.ToTable("customers");
            customer.Property(c => c.Id).HasColumnName("id");
            customer.Property(c => c.Email).HasColumnName("email");
        });
}
