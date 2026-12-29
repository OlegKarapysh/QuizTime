#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ef-migrations-003 (marked answer: a).
// Starts the question's context, unchanged, against PostgreSQL 16 (QUIZTIME_PG), with a migration and a snapshot as
// dotnet ef writes them: with the time of their creation. It starts twice, the second time with a snapshot that is newer
// than the model, as after one more migration. As a control, the same model with a fixed time must migrate and insert the
// row, so the seed's changing value is what decides.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

const string marked = "a";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

var first = await StartAsync();
var tables = await CountTablesAsync();
Generated.At = DateTime.UtcNow;
var afterOneMore = await StartAsync();

await using var control = new FixedContext(new DbContextOptionsBuilder<FixedContext>().UseNpgsql(connectionString).Options);
await control.Database.MigrateAsync();
var row = await control.Set<Currency>().SingleAsync();
var controls = row is { Id: 1, Code: "EUR" } && row.UpdatedAt == Generated.Fixed;

const string refused = "InvalidOperationException: PendingModelChangesWarning";
var observed = $"first start [{first}], currency tables {tables}, start after one more migration [{afterOneMore}], fixed time {(controls ? "works" : "fails")}";
var options = new Dictionary<string, bool>
{
    ["a"] = first == refused && afterOneMore == refused && tables == 0,
    ["b"] = first == "inserted" && afterOneMore == "inserted",
    ["c"] = first == "inserted" && afterOneMore == "updated",
    ["d"] = first == "inserted" && afterOneMore.StartsWith("PostgresException"),
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ef-migrations-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ef-migrations-003: {observed}; only option {marked} matches");
return 0;

async Task<string> StartAsync()
{
    await using var db = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options);
    try
    {
        await db.Database.MigrateAsync();
        var currency = await db.Set<Currency>().SingleAsync();
        return currency.UpdatedAt == Generated.InMigration ? "inserted" : "updated";
    }
    catch (Exception e)
    {
        return $"{e.GetType().Name}: {(e.Message.Contains("PendingModelChangesWarning") ? "PendingModelChangesWarning" : e.Message)}";
    }
}

async Task<int> CountTablesAsync()
{
    await using var db = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options);
    return await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM pg_tables WHERE tablename = 'Currency'""").SingleAsync();
}

static class Generated
{
    public static readonly DateTime Fixed = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
    public static readonly DateTime InMigration = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    // The time in the question's snapshot: that of the first migration, later that of one more.
    public static DateTime At { get; set; } = InMigration;
}

class FixedContext(DbContextOptions<FixedContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Currency>().HasData(
            new Currency { Id = 1, Code = "EUR", UpdatedAt = Generated.Fixed });
    }
}

abstract class AddCurrencies(DateTime updatedAt) : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Currency",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false),
                Code = table.Column<string>(type: "text", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_Currency", x => x.Id));
        migrationBuilder.InsertData(
            table: "Currency",
            columns: ["Id", "Code", "UpdatedAt"],
            columnTypes: ["integer", "text", "timestamp with time zone"],
            values: [1, "EUR", updatedAt]);
    }
}

[DbContext(typeof(ShopContext))]
[Migration("20261228090000_AddCurrencies")]
class QuestionMigration() : AddCurrencies(Generated.InMigration);

[DbContext(typeof(FixedContext))]
[Migration("20261228090000_AddCurrencies")]
class FixedMigration() : AddCurrencies(Generated.Fixed);

abstract class Snapshot(DateTime updatedAt) : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasAnnotation("ProductVersion", "10.0.0").HasAnnotation("Relational:MaxIdentifierLength", 63);
        modelBuilder.UseIdentityByDefaultColumns();
        modelBuilder.Entity("Currency", b =>
        {
            b.Property<int>("Id").ValueGeneratedOnAdd().HasColumnType("integer");
            b.Property<int>("Id").UseIdentityByDefaultColumn();
            b.Property<string>("Code").IsRequired().HasColumnType("text");
            b.Property<DateTime>("UpdatedAt").HasColumnType("timestamp with time zone");
            b.HasKey("Id");
            b.ToTable("Currency");
            b.HasData(new { Id = 1, Code = "EUR", UpdatedAt = updatedAt });
        });
    }
}

[DbContext(typeof(ShopContext))]
class QuestionSnapshot() : Snapshot(Generated.At);

[DbContext(typeof(FixedContext))]
class FixedSnapshot() : Snapshot(Generated.Fixed);

// --- snippet types ---
public class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Currency>().HasData(
            new Currency { Id = 1, Code = "EUR", UpdatedAt = DateTime.UtcNow });
    }
}

public class Currency
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public DateTime UpdatedAt { get; set; }
}
