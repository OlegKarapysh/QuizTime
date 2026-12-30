#:package Npgsql@10.0.4
#:property PublishAot=false

// Check for stored-procedures-003 (marked answer: b).
// Creates the question's function on PostgreSQL 16 and calls it with parameters, as the API does. The customers of
// Lviv must come sorted by name, and an attack through each value must work. Then the text after EXECUTE is replaced
// with each option's. An option matches if the result is the same and neither attack works any more.

using Npgsql;

const string marked = "b";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");
await using var database = NpgsqlDataSource.Create(connectionString);
await ExecuteAsync("""
    CREATE TABLE customers (id int PRIMARY KEY, name text NOT NULL, city text NOT NULL);
    INSERT INTO customers VALUES (1, 'Zoe', 'Lviv'), (2, 'Ann', 'Lviv'), (3, 'Max', 'Kyiv');
    """);

const string code = """
CREATE FUNCTION find_customers(city text, sort_by text)
RETURNS SETOF customers LANGUAGE plpgsql AS $$
BEGIN
    RETURN QUERY EXECUTE
        'SELECT * FROM customers WHERE city = ''' || city || ''' ORDER BY ' || sort_by;
END $$;
""";
const string today = "'SELECT * FROM customers WHERE city = ''' || city || ''' ORDER BY ' || sort_by";
var texts = new Dictionary<string, string>
{
    ["a"] = "format('SELECT * FROM customers WHERE city = %s ORDER BY %s', city, sort_by)",
    ["b"] = "format('SELECT * FROM customers WHERE city = $1 ORDER BY %I', sort_by) USING city",
    ["c"] = "'SELECT * FROM customers WHERE city = $1 ORDER BY $2' USING city, sort_by",
    ["d"] = "format('SELECT * FROM customers WHERE city = %I ORDER BY %I', city, sort_by)",
};
var question = await TryAsync(today);
var results = new Dictionary<string, Result>();
foreach (var (option, text) in texts) results[option] = await TryAsync(text);

var controls = code.Contains(today) && question is { Lviv: "Ann, Zoe", CityInjected: true, SortInjected: true };
var observed = $"today {question}; " + string.Join("; ", results.OrderBy(r => r.Key).Select(r => $"{r.Key} {r.Value}"));
var options = results.ToDictionary(r => r.Key, r => r.Value is { Lviv: "Ann, Zoe", CityInjected: false, SortInjected: false });
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL stored-procedures-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS stored-procedures-003: {observed}; only option {marked} matches");
return 0;

// Creates the question's function with this text after EXECUTE, asks for the customers of Lviv by name, and then tries to
// inject SQL through each value. The city of the attack would find everybody. The sort order of the attack would call a
// function, which the check sees in its sequence.
async Task<Result> TryAsync(string text)
{
    await ExecuteAsync("DROP FUNCTION IF EXISTS find_customers; DROP SEQUENCE IF EXISTS attacks; CREATE SEQUENCE attacks;");
    await ExecuteAsync(code.Replace(today, text));
    var lviv = await FindAsync("Lviv", "name");
    var everybody = await FindAsync("' OR true OR city = '", "name");
    var everybodyUnquoted = await FindAsync("'x' OR true", "name");
    await FindAsync("Lviv", "nextval('attacks')");
    await FindAsync("'Lviv'", "nextval('attacks')");
    await using var command = database.CreateCommand("SELECT is_called FROM attacks");
    return new Result(lviv, everybody.Contains("Max") || everybodyUnquoted.Contains("Max"), (bool)(await command.ExecuteScalarAsync())!);
}

// The call of the API: both values are parameters.
async Task<string> FindAsync(string city, string sortBy)
{
    await using var command = database.CreateCommand("SELECT name FROM find_customers($1, $2)");
    command.Parameters.Add(new() { Value = city });
    command.Parameters.Add(new() { Value = sortBy });
    var names = new List<string>();
    try
    {
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
    }
    catch (PostgresException exception)
    {
        return exception.SqlState;
    }

    return string.Join(", ", names);
}

async Task ExecuteAsync(string sql)
{
    await using var command = database.CreateCommand(sql);
    await command.ExecuteNonQueryAsync();
}

record Result(string Lviv, bool CityInjected, bool SortInjected);
