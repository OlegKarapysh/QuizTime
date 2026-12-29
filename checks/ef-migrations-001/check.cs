#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ef-migrations-001 (marked answer: c).
// Creates the database with EnsureCreated, stores an order, and then starts the way the question says, against
// PostgreSQL 16 (QUIZTIME_PG). The migration and the snapshot are written out as dotnet ef generates them; EF Core must
// find no difference between them and the model. As a control, the explanation's fix, recording the migration by hand,
// must let MigrateAsync succeed with the order still there.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

const string marked = "c";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

await using (var db = new ShopContext(connectionString))
{
    await db.Database.EnsureCreatedAsync();
    db.Add(new Order { Id = 1, Number = "A-1" });
    await db.SaveChangesAsync();
}

string start, applied, orders, fixedStart;
bool modelMatches;
await using (var db = new ShopContext(connectionString))
{
    modelMatches = !db.Database.HasPendingModelChanges();
    start = await MigrateAsync(db);
    applied = string.Join(", ", await db.Database.GetAppliedMigrationsAsync());
    orders = await OrdersAsync(db);
}

await using (var db = new ShopContext(connectionString))
{
    var history = db.GetService<IHistoryRepository>();
    await db.Database.ExecuteSqlRawAsync(history.GetCreateIfNotExistsScript());
    await db.Database.ExecuteSqlRawAsync(history.GetInsertScript(new HistoryRow("20261201090000_InitialCreate", "10.0.0")));
    fixedStart = $"{await MigrateAsync(db)}, orders {await OrdersAsync(db)}";
}

var controls = modelMatches && fixedStart == "ok, orders A-1";
var observed = $"MigrateAsync [{start}], recorded [{applied}], orders [{orders}]; after recording it by hand [{fixedStart}]";
var options = new Dictionary<string, bool>
{
    // With no table missing, options a and b would look the same from outside: the start succeeds and is recorded.
    ["a"] = start == "ok" && applied != "" && orders == "A-1",
    ["b"] = start == "ok" && applied != "" && orders == "A-1",
    ["c"] = start == "42P07" && applied == "" && orders == "A-1",
    ["d"] = start == "ok" && orders == "",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ef-migrations-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ef-migrations-001: {observed}; only option {marked} matches");
return 0;

static async Task<string> MigrateAsync(ShopContext db)
{
    try
    {
        await db.Database.MigrateAsync();
        return "ok";
    }
    catch (PostgresException e)
    {
        return e.SqlState;
    }
}

static async Task<string> OrdersAsync(ShopContext db) => string.Join(", ", await db.Set<Order>().Select(o => o.Number).ToListAsync());

class Order
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
}

class ShopContext(string connectionString) : DbContext
{
    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseNpgsql(connectionString);

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Order>().ToTable("Orders").Property(o => o.Id).ValueGeneratedNever();
}

[DbContext(typeof(ShopContext))]
[Migration("20261201090000_InitialCreate")]
class InitialCreate : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.CreateTable(
        name: "Orders",
        columns: table => new
        {
            Id = table.Column<int>(type: "integer", nullable: false),
            Number = table.Column<string>(type: "text", nullable: false),
        },
        constraints: table => table.PrimaryKey("PK_Orders", x => x.Id));
}

[DbContext(typeof(ShopContext))]
class ShopContextModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasAnnotation("ProductVersion", "10.0.0").HasAnnotation("Relational:MaxIdentifierLength", 63);
        modelBuilder.UseIdentityByDefaultColumns();
        modelBuilder.Entity("Order", b =>
        {
            b.Property<int>("Id").HasColumnType("integer");
            b.Property<string>("Number").IsRequired().HasColumnType("text");
            b.HasKey("Id");
            b.ToTable("Orders");
        });
    }
}
