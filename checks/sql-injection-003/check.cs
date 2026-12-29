#:property PublishAot=false
#:package Npgsql@10.0.4

// Check for sql-injection-003 (marked answer: a).
// Runs the question's sign-up and nightly count unchanged against PostgreSQL 16 (QUIZTIME_PG), with 500 orders of other
// customers and the name x' OR 'a' = 'a. Options c and d claim that a statement fails; then the check would end with
// that exception instead of PASS. The count tells a from b, and the stored name must be exactly the one that was typed.
// Control: with a parameter in the last query as well, the count is 0.

using Npgsql;

const string marked = "a";
await using var dataSource = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks."));
await using (var setup = dataSource.CreateCommand("""
    CREATE TABLE customers (id int GENERATED ALWAYS AS IDENTITY PRIMARY KEY, name text NOT NULL);
    CREATE TABLE orders (id int PRIMARY KEY, customer_name text NOT NULL);
    INSERT INTO orders SELECT n, 'Customer ' || n % 40 FROM generate_series(1, 500) AS n;
    """))
    await setup.ExecuteNonQueryAsync();

const string name = "x' OR 'a' = 'a";
const int id = 1;

// --- snippet statements ---
// Sign-up
await using var insert = dataSource.CreateCommand(
    "INSERT INTO customers (name) VALUES (@name)");
insert.Parameters.AddWithValue("name", name);
await insert.ExecuteNonQueryAsync();

// Every night, for each customer
await using var read = dataSource.CreateCommand(
    "SELECT name FROM customers WHERE id = @id");
read.Parameters.AddWithValue("id", id);
var storedName = (string)(await read.ExecuteScalarAsync())!;

await using var count = dataSource.CreateCommand(
    $"SELECT count(*) FROM orders WHERE customer_name = '{storedName}'");
var orderCount = (long)(await count.ExecuteScalarAsync())!;
// --- end snippet statements ---

await using var safe = dataSource.CreateCommand("SELECT count(*) FROM orders WHERE customer_name = @name");
safe.Parameters.AddWithValue("name", storedName);
var withParameter = (long)(await safe.ExecuteScalarAsync())!;

var observed = $"stored name {storedName}; orderCount {orderCount}; with a parameter in the last query {withParameter}";
var options = new Dictionary<string, bool>
{
    ["a"] = orderCount == 500,
    ["b"] = orderCount == 0,
    ["c"] = false, // the last query ran
    ["d"] = false, // the sign-up worked
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (storedName != name || withParameter != 0 || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL sql-injection-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS sql-injection-003: {observed}; only option {marked} matches");
return 0;
