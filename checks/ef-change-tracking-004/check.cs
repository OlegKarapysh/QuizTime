#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ef-change-tracking-004 (marked answer: b).
// Seeds customer 42 (credit limit 5000, notes "VIP, call first") in PostgreSQL 16 (QUIZTIME_PG), then runs the
// question's statements unchanged on a fresh ShopContext with a patch that clears the notes. It captures every
// command sent and row 42 afterwards, and passes only if exactly one option matches and it is the marked one.

using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

const string marked = "b";
const string updateThree = "UPDATE \"Customers\" SET \"Email\" = @p0, \"Name\" = @p1, \"Notes\" = @p2 WHERE \"Id\" = @p3;";
const string updateTwo = "UPDATE \"Customers\" SET \"Email\" = @p0, \"Name\" = @p1 WHERE \"Id\" = @p2;";
const string updateAll = "UPDATE \"Customers\" SET \"CreditLimit\" = @p0, \"Email\" = @p1, \"Name\" = @p2, \"Notes\" = @p3 WHERE \"Id\" = @p4;";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");
var sent = new List<string>();
var plain = new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options;

await using (var setup = new ShopContext(plain))
{
    await setup.Database.EnsureCreatedAsync();
    setup.Customers.Add(new Customer { Id = 42, Name = "Ada", Email = "ada@example.com", CreditLimit = 5000m, Notes = "VIP, call first" });
    await setup.SaveChangesAsync();
}

await using var db = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).AddInterceptors(new Capture(sent)).Options);
var patch = new CustomerPatch("Ada Lovelace", "ada.lovelace@example.com", null);

// --- snippet statements ---
var customer = new Customer { Id = 42 };
db.Customers.Attach(customer);

customer.Name = patch.Name;
customer.Email = patch.Email;
customer.Notes = patch.Notes;

await db.SaveChangesAsync();
// --- end snippet statements ---

await using var verify = new ShopContext(plain);
var row = await verify.Customers.AsNoTracking().SingleAsync(c => c.Id == 42);
var commands = sent.Select(sql => string.Join(" ", sql.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))).ToList();
var observed = $"commands [{string.Join(" | ", commands)}]; row 42 is ({row.Name}, {row.Email}, {row.CreditLimit}, {row.Notes ?? "NULL"})";
var renamed = row is { Name: "Ada Lovelace", Email: "ada.lovelace@example.com" };

var options = new Dictionary<string, bool>
{
    ["a"] = commands is [updateThree] && renamed && row is { CreditLimit: 5000m, Notes: null },
    ["b"] = commands is [updateTwo] && renamed && row is { CreditLimit: 5000m, Notes: "VIP, call first" },
    ["c"] = commands is [updateAll] && renamed && row is { CreditLimit: 0m, Notes: null },
    ["d"] = commands is [] && row is { Name: "Ada", CreditLimit: 5000m, Notes: "VIP, call first" },
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ef-change-tracking-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ef-change-tracking-004: {observed}; only option {marked} matches");
return 0;

class Capture(List<string> sent) : DbCommandInterceptor
{
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        sent.Add(command.CommandText);
        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        sent.Add(command.CommandText);
        return ValueTask.FromResult(result);
    }
}

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
}

// --- snippet types ---
record CustomerPatch(string Name, string Email, string? Notes);

class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public decimal CreditLimit { get; set; }
    public string? Notes { get; set; }
}
