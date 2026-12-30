#:package Npgsql@10.0.4
#:property PublishAot=false

// Check for stored-procedures-002 (marked answer: c).
// Runs the question's code on 25 old orders with a batch size of 10 instead of 10,000, and then with each option's
// change. A trigger writes down the transaction of every batch. The question's code must fail with the quoted error.
// An option matches if all orders are deleted in three transactions, one for each batch.

using Npgsql;

const string marked = "c";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");
await using var database = NpgsqlDataSource.Create(connectionString);

const string code = """
CREATE FUNCTION delete_old_orders(before timestamptz) RETURNS void
LANGUAGE plpgsql AS $$
BEGIN
    LOOP
        DELETE FROM orders WHERE id IN (
            SELECT id FROM orders WHERE created_at < before LIMIT 10000);
        EXIT WHEN NOT FOUND;
        COMMIT;
    END LOOP;
END $$;

SELECT delete_old_orders('2026-01-01');
""";
const string loopStart = "    LOOP\n";
const string commit = "        COMMIT;\n";
const string call = "SELECT delete_old_orders('2026-01-01');";
var procedure = code.Replace("CREATE FUNCTION", "CREATE PROCEDURE").Replace(" RETURNS void", "").Replace("SELECT delete_old", "CALL delete_old");
var results = new Dictionary<string, string>
{
    ["today"] = await RunAsync(code),
    ["b"] = await RunAsync(code.Replace(commit, "        SAVEPOINT batch;\n")),
    ["c"] = await RunAsync(procedure),
    ["d"] = await RunAsync(code.Replace(loopStart, loopStart + "        START TRANSACTION;\n")),
    ["a"] = await RunAsync(code.Replace(loopStart, loopStart + "        BEGIN\n")
        .Replace("        EXIT WHEN NOT FOUND;\n" + commit, "        EXIT WHEN NOT FOUND;\n        EXCEPTION WHEN deadlock_detected THEN NULL;\n        END;\n")),
};

var controls = results["today"] == "2D000: invalid transaction termination" && procedure.Contains("CALL");
var observed = string.Join("; ", results.OrderBy(r => r.Key).Select(r => $"{r.Key}: {r.Value}"));
var options = results.Where(r => r.Key != "today").ToDictionary(r => r.Key, r => r.Value == "25 orders deleted in 3 transactions");
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL stored-procedures-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS stored-procedures-002: {observed}; only option {marked} matches");
return 0;

// Runs a version of the code on 25 old orders. A trigger writes down the transaction of each batch that deletes something.
async Task<string> RunAsync(string sql)
{
    await ExecuteAsync("""
        DROP SCHEMA public CASCADE;
        CREATE SCHEMA public;
        CREATE TABLE orders (id int PRIMARY KEY, created_at timestamptz NOT NULL);
        INSERT INTO orders SELECT i, '2025-01-01Z' FROM generate_series(1, 25) i;
        CREATE TABLE batches (transaction_id xid8);
        CREATE FUNCTION note_batch() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            INSERT INTO batches SELECT pg_current_xact_id() WHERE EXISTS (SELECT FROM deleted);
            RETURN NULL;
        END $$;
        CREATE TRIGGER note_batch AFTER DELETE ON orders REFERENCING OLD TABLE AS deleted
            FOR EACH STATEMENT EXECUTE FUNCTION note_batch();
        """);
    // Two commands, as in the question: first the definition, then the call.
    var split = sql.LastIndexOf("$$;") + 3;
    try
    {
        await ExecuteAsync(sql[..split].Replace("LIMIT 10000", "LIMIT 10"));
        await ExecuteAsync(sql[split..]);
    }
    catch (PostgresException exception)
    {
        return $"{exception.SqlState}: {exception.MessageText}";
    }

    await using var count = database.CreateCommand("SELECT 25 - (SELECT count(*) FROM orders), count(DISTINCT transaction_id) FROM batches");
    await using var reader = await count.ExecuteReaderAsync();
    await reader.ReadAsync();
    return $"{reader.GetInt64(0)} orders deleted in {reader.GetInt64(1)} transactions";
}

async Task ExecuteAsync(string sql)
{
    await using var command = database.CreateCommand(sql);
    await command.ExecuteNonQueryAsync();
}
