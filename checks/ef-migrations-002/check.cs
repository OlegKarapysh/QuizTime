#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ef-migrations-002 (marked answer: b).
// Two contexts stand for the two deployments, with the same migration ids and tables, against PostgreSQL 16
// (QUIZTIME_PG). In the second one AddOrderNote adds both columns and the snapshot matches the model. The first is
// migrated, then the second. As a control, the second must create both columns when it runs in an empty schema, so its
// Up is right.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

const string marked = "b";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

var firstDeploy = await DeployAsync(new LastWeek(connectionString));
var secondDeploy = await DeployAsync(new Today(connectionString));

await using (var admin = new LastWeek(connectionString)) await admin.Database.ExecuteSqlRawAsync("CREATE SCHEMA empty");
var emptySchema = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = "empty" }.ConnectionString;
var newDatabase = await DeployAsync(new Today(emptySchema));

const string bothIds = "20261201090000_InitialCreate, 20261215090000_AddOrderNote";
var controls = firstDeploy == new Deploy(true, "ok", bothIds, "ok") && newDatabase == new Deploy(true, "ok", bothIds, "ok");
var observed = $"staging: start {secondDeploy.Start}, query {secondDeploy.Query}; new database: start {newDatabase.Start}, query {newDatabase.Query}";
var options = new Dictionary<string, bool>
{
    ["a"] = secondDeploy.Start == "InvalidOperationException",
    ["b"] = secondDeploy is { ModelMatches: true, Start: "ok", Query: "42703" },
    ["c"] = secondDeploy.Start == "42701",
    ["d"] = secondDeploy is { Start: "ok", Query: "ok" },
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ef-migrations-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ef-migrations-002: {observed}; only option {marked} matches");
return 0;

static async Task<Deploy> DeployAsync(ShopContext context)
{
    await using var db = context;
    var modelMatches = !db.Database.HasPendingModelChanges();
    var start = await TryAsync(() => db.Database.MigrateAsync());
    var applied = string.Join(", ", await db.Database.GetAppliedMigrationsAsync());
    return new Deploy(modelMatches, start, applied, await TryAsync(db.QueryOrdersAsync));
}

static async Task<string> TryAsync(Func<Task> action)
{
    try
    {
        await action();
        return "ok";
    }
    catch (PostgresException e)
    {
        return e.SqlState;
    }
    catch (InvalidOperationException e)
    {
        return e.GetType().Name;
    }
}

record Deploy(bool ModelMatches, string Start, string Applied, string Query);

class OrderOfLastWeek
{
    public int Id { get; set; }
    public string? Note { get; set; }
}

class OrderOfToday
{
    public int Id { get; set; }
    public string? Note { get; set; }
    public int? Priority { get; set; }
}

abstract class ShopContext(string connectionString) : DbContext
{
    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseNpgsql(connectionString);

    public abstract Task QueryOrdersAsync();
}

class LastWeek(string connectionString) : ShopContext(connectionString)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<OrderOfLastWeek>().ToTable("Orders").Property(o => o.Id).ValueGeneratedNever();

    public override Task QueryOrdersAsync() => Set<OrderOfLastWeek>().ToListAsync();
}

class Today(string connectionString) : ShopContext(connectionString)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<OrderOfToday>().ToTable("Orders").Property(o => o.Id).ValueGeneratedNever();

    public override Task QueryOrdersAsync() => Set<OrderOfToday>().ToListAsync();
}

abstract class InitialCreate : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.CreateTable(
        name: "Orders",
        columns: table => new { Id = table.Column<int>(type: "integer", nullable: false) },
        constraints: table => table.PrimaryKey("PK_Orders", x => x.Id));
}

[DbContext(typeof(LastWeek))]
[Migration("20261201090000_InitialCreate")]
class InitialCreateOfLastWeek : InitialCreate;

[DbContext(typeof(Today))]
[Migration("20261201090000_InitialCreate")]
class InitialCreateOfToday : InitialCreate;

[DbContext(typeof(LastWeek))]
[Migration("20261215090000_AddOrderNote")]
class AddOrderNote : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(name: "Note", table: "Orders", type: "text", nullable: true);
}

[DbContext(typeof(Today))]
[Migration("20261215090000_AddOrderNote")]
class EditedAddOrderNote : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "Note", table: "Orders", type: "text", nullable: true);
        migrationBuilder.AddColumn<int>(name: "Priority", table: "Orders", type: "integer", nullable: true);
    }
}

abstract class Snapshot(string entity, bool withPriority) : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasAnnotation("ProductVersion", "10.0.0").HasAnnotation("Relational:MaxIdentifierLength", 63);
        modelBuilder.UseIdentityByDefaultColumns();
        modelBuilder.Entity(entity, b =>
        {
            b.Property<int>("Id").HasColumnType("integer");
            b.Property<string>("Note").HasColumnType("text");
            if (withPriority) b.Property<int?>("Priority").HasColumnType("integer");
            b.HasKey("Id");
            b.ToTable("Orders");
        });
    }
}

[DbContext(typeof(LastWeek))]
class SnapshotOfLastWeek() : Snapshot("OrderOfLastWeek", withPriority: false);

[DbContext(typeof(Today))]
class SnapshotOfToday() : Snapshot("OrderOfToday", withPriority: true);
