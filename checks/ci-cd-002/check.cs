#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for ci-cd-002 (marked answer: c).
// Plays the moments of a rolling release at which an old and a new version of the app use one PostgreSQL 16 database
// (QUIZTIME_PG). A version is a context with its own Customer; a request saves a customer and reads all phone numbers.
// With the question's migration, the old version must fail with the error of the stem. An option matches if every
// version that runs at some moment can save and sees the numbers that the other one saved. Option c is played to the
// end: both columns, then reading from the new one, then a version without Phone, and only then the drop. As a control,
// a version that reads from the new column in the first of these releases must miss the numbers from the old servers,
// and a number that an old server changes there must stay outdated in the new column until every row is copied.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

const string marked = "c";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

// The versions of the app. OldShop knows Phone, NewShop knows PhoneNumber, and the two in between know both columns.
var oldShop = new ShopVersion("old", () => new OldShop(connectionString), phone => new OldCustomer { Phone = phone },
    db => db.Set<OldCustomer>().Select(c => c.Phone));
var newShop = new ShopVersion("new", () => new NewShop(connectionString), phone => new NewCustomer { PhoneNumber = phone },
    db => db.Set<NewCustomer>().Select(c => c.PhoneNumber));
var bothReadOld = new ShopVersion("both columns", () => new BothShop(connectionString), phone => new BothCustomer { Phone = phone, PhoneNumber = phone },
    db => db.Set<BothCustomer>().Select(c => c.Phone));
var bothReadNew = bothReadOld with { Name = "both columns, reads the new one", Read = db => db.Set<BothCustomer>().Select(c => c.PhoneNumber) };
var retryingShop = oldShop with { Name = "old with retries", Open = () => new OldShop(connectionString, retry: true) };

// The question: the migration first, and then a mix of old and new servers.
await CreateDatabaseAsync();
await MigrateAsync(new RenamePhone());
var question = await ServeAsync(newShop, oldShop);
var withRetries = await ServeAsync(newShop, retryingShop);

// Option a: the same mix, with the migration still to come.
await CreateDatabaseAsync();
var migrationLast = await ServeAsync(oldShop, newShop);

// Option b: the rename in a transaction with a lock; an old server asks while it runs, and once more when it's done.
await CreateDatabaseAsync();
var locked = await RenameWithLockAsync();

// Option c, up to the release that drops the old column.
await CreateDatabaseAsync();
await ExecuteAsync("""ALTER TABLE "Customers" ADD "PhoneNumber" text""");
var expanded = await ServeAsync(oldShop, bothReadOld);
var readTooEarly = await ServeAsync(oldShop, bothReadNew);
var stale = await ChangePhoneOnOldServerAsync();
await ExecuteAsync("""UPDATE "Customers" SET "PhoneNumber" = "Phone" """);
var staleAfterCopy = await CountStaleAsync();
var readsMoved = await ServeAsync(bothReadOld, bothReadNew);
var writesMoved = await ServeAsync(bothReadNew, newShop);
await ExecuteAsync("""ALTER TABLE "Customers" DROP COLUMN "Phone" """);
var dropped = await ServeAsync(newShop);

var controls = question.Contains("read 42703 column c.Phone does not exist") && question.StartsWith("new: ok; old: save 42703")
    && readTooEarly.EndsWith("read a phone number is missing") && (stale, staleAfterCopy) == (1, 0);
var observed = $"after the rename [{question}]; a [{migrationLast}]; b [{locked}]; "
    + $"c [{string.Join(" | ", expanded, readsMoved, writesMoved, dropped)}], numbers outdated by an old server: {stale}, after copying every row: {staleAfterCopy}; d [{withRetries}]";
var options = new Dictionary<string, bool>
{
    ["a"] = AllAnswer(migrationLast),
    ["b"] = AllAnswer(locked),
    ["c"] = AllAnswer(expanded) && AllAnswer(readsMoved) && AllAnswer(writesMoved) && AllAnswer(dropped),
    ["d"] = AllAnswer(withRetries),
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ci-cd-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ci-cd-002: {observed}; only option {marked} matches");
return 0;

static bool AllAnswer(string result) => result.Split("; ").All(answer => answer.EndsWith(": ok"));

// Lets every version save a customer, and then lets every version read what all of them have saved.
async Task<string> ServeAsync(params ShopVersion[] versions)
{
    var saved = new List<string>();
    var answers = new List<string>();
    foreach (var version in versions) saved.Add(await TryAsync(() => SaveAsync(version)));
    foreach (var (version, save) in versions.Zip(saved))
    {
        var read = await TryAsync(() => ReadAsync(version));
        answers.Add($"{version.Name}: {(save == "ok" && read == "ok" ? "ok" : $"save {save}, read {read}")}");
    }

    return string.Join("; ", answers);
}

static async Task SaveAsync(ShopVersion version)
{
    await using var db = version.Open();
    db.Add(version.Create("555-0100"));
    await db.SaveChangesAsync();
}

static async Task ReadAsync(ShopVersion version)
{
    await using var db = version.Open();
    var phones = await version.Read(db).ToListAsync();
    if (phones.Contains(null)) throw new InvalidDataException("a phone number is missing");
}

static async Task<string> TryAsync(Func<Task> request)
{
    try
    {
        await request();
        return "ok";
    }
    catch (Exception e) when (e is InvalidDataException or PostgresException or DbUpdateException { InnerException: PostgresException })
    {
        return (e as PostgresException ?? e.InnerException as PostgresException) is { } error ? $"{error.SqlState} {error.MessageText}" : e.Message;
    }
}

// The database that the old version has worked with, with one customer in it.
async Task CreateDatabaseAsync()
{
    await ExecuteAsync("""DROP TABLE IF EXISTS "Customers" """);
    await ExecuteAsync("""CREATE TABLE "Customers" ("Id" int GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "Phone" text)""");
    await SaveAsync(oldShop);
}

async Task ExecuteAsync(string sql)
{
    await using var db = new OldShop(connectionString);
    await db.Database.ExecuteSqlRawAsync(sql);
}

// Changes the number of the last customer, whom a version with both columns has saved, and counts the outdated numbers.
async Task<int> ChangePhoneOnOldServerAsync()
{
    await using var db = new OldShop(connectionString);
    var customer = await db.Customers.OrderBy(c => c.Id).LastAsync();
    customer.Phone = "555-0199";
    await db.SaveChangesAsync();
    return await CountStaleAsync();
}

async Task<int> CountStaleAsync()
{
    await using var db = new BothShop(connectionString);
    return await db.Customers.CountAsync(c => c.PhoneNumber != null && c.PhoneNumber != c.Phone);
}

// Runs the commands that EF Core generates for the migration, in a transaction, as MigrateAsync does.
async Task MigrateAsync(Migration migration)
{
    await using var db = new NewShop(connectionString);
    var commands = db.GetService<IMigrationsSqlGenerator>().Generate(migration.UpOperations);
    await db.GetService<IMigrationCommandExecutor>().ExecuteNonQueryAsync(commands, db.GetService<IRelationalConnection>());
}

async Task<string> RenameWithLockAsync()
{
    await using var connection = new NpgsqlConnection(connectionString);
    await connection.OpenAsync();
    Task<string> waiting;
    await using (var transaction = await connection.BeginTransactionAsync())
    {
        await using var rename = new NpgsqlCommand("""LOCK TABLE "Customers"; ALTER TABLE "Customers" RENAME COLUMN "Phone" TO "PhoneNumber" """, connection, transaction);
        await rename.ExecuteNonQueryAsync();
        waiting = TryAsync(() => ReadAsync(oldShop));
        await using var isWaiting = new NpgsqlCommand("SELECT EXISTS (SELECT FROM pg_locks WHERE relation = '\"Customers\"'::regclass AND NOT granted)", connection, transaction);
        while (!waiting.IsCompleted && !(bool)(await isWaiting.ExecuteScalarAsync())!) await Task.Delay(20);
        await transaction.CommitAsync();
    }

    return $"old, waiting: {await waiting}; {await ServeAsync(newShop, oldShop)}";
}

record ShopVersion(string Name, Func<DbContext> Open, Func<string, object> Create, Func<DbContext, IQueryable<string?>> Read);

class OldCustomer
{
    public int Id { get; set; }
    public string? Phone { get; set; }
}

class NewCustomer
{
    public int Id { get; set; }
    public string? PhoneNumber { get; set; }
}

class BothCustomer
{
    public int Id { get; set; }
    public string? Phone { get; set; }
    public string? PhoneNumber { get; set; }
}

class OldShop(string connectionString, bool retry = false) : DbContext
{
    public DbSet<OldCustomer> Customers => Set<OldCustomer>();
    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseNpgsql(connectionString, npgsql => { if (retry) npgsql.EnableRetryOnFailure(); });
}

class NewShop(string connectionString) : DbContext
{
    public DbSet<NewCustomer> Customers => Set<NewCustomer>();
    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseNpgsql(connectionString);
}

class BothShop(string connectionString) : DbContext
{
    public DbSet<BothCustomer> Customers => Set<BothCustomer>();
    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseNpgsql(connectionString);
}

// --- snippet types ---
public partial class RenamePhone : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "Phone", table: "Customers", newName: "PhoneNumber");
    }
}
