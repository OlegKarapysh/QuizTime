#:property PublishAot=false
#:package Npgsql@10.0.4

// Check for sql-injection-001 (marked answer: b).
// Runs the question's query unchanged against PostgreSQL 16 (QUIZTIME_PG) with sort = "price". The rows are stored out
// of price order, so an ORDER BY that sorts by price would show. The same query then runs with other texts: a column, a
// direction, and two that fail or do damage if they're ever run as SQL. If the text had any effect on the SQL, the rows
// or the outcome would change. Controls: with the column written into the SQL, the rows do come back by price; and a
// parameter in place of a table name is a syntax error (42601), unlike the one in ORDER BY.

using Npgsql;

const string marked = "b";
await using var dataSource = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks."));
await using (var setup = dataSource.CreateCommand("""
    CREATE TABLE products (name text, price numeric);
    INSERT INTO products VALUES ('Plate', 9), ('Mug', 5), ('Bowl', 7), ('Cup', 4);
    """))
    await setup.ExecuteNonQueryAsync();

const string sort = "price";
if (await Query("SELECT name, price FROM products ORDER BY @sort", sort) is var first && first.StartsWith("error", StringComparison.Ordinal))
{
    Console.Error.WriteLine($"FAIL sql-injection-001: the query gives {first}, which matches option c; marked {marked}");
    return 1;
}

// --- snippet statements ---
await using var command = dataSource.CreateCommand(
    "SELECT name, price FROM products ORDER BY @sort");
command.Parameters.AddWithValue("sort", sort);

await using var reader = await command.ExecuteReaderAsync();
// --- end snippet statements ---

var rows = await Names(reader);
var byPrice = await Query("SELECT name, price FROM products ORDER BY price", null);
string[] others = ["name", "price DESC", "(SELECT 1 / 0)", "price; DROP TABLE products"];
var othersSame = true;
foreach (var other in others) othersSame &= await Query("SELECT name, price FROM products ORDER BY @sort", other) == rows;

var asTable = await Query("SELECT name, price FROM @sort", "products");

var observed = $"sort = price gives {rows}; by price it would be {byPrice}; four other texts, two of them attacks, {(othersSame ? "give the same rows" : "change the result")}; as a table name: {asTable}";
var options = new Dictionary<string, bool>
{
    ["a"] = rows == byPrice && othersSame,
    ["b"] = rows != byPrice && othersSame,
    ["c"] = false, // the query ran
    ["d"] = rows == byPrice && !othersSame,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (byPrice != "Cup, Mug, Bowl, Plate" || asTable != "error 42601" || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL sql-injection-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS sql-injection-001: {observed}; only option {marked} matches");
return 0;

async Task<string> Query(string sql, string? sortText)
{
    try
    {
        await using var query = dataSource.CreateCommand(sql);
        if (sortText is not null) query.Parameters.AddWithValue("sort", sortText);
        await using var result = await query.ExecuteReaderAsync();
        return await Names(result);
    }
    catch (PostgresException e)
    {
        return $"error {e.SqlState}";
    }
}

static async Task<string> Names(NpgsqlDataReader result)
{
    var names = new List<string>();
    while (await result.ReadAsync()) names.Add(result.GetString(0));
    return string.Join(", ", names);
}
