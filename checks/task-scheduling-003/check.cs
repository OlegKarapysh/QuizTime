#:package Npgsql@10.0.4
#:property PublishAot=false

// Check for task-scheduling-003 (marked answer: c).
// Creates the question's table on PostgreSQL 16 and lets three instances, each with its own connection, follow each
// option on two days. Two instances start at the same moment, held together between looking and sending, and the
// third one when they are done. An option matches if the mails are sent once on each day.

using Npgsql;

const string marked = "c";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");
await using var database = NpgsqlDataSource.Create(connectionString);

const string code = """
CREATE TABLE job_runs (
    job text NOT NULL,
    day date NOT NULL,
    PRIMARY KEY (job, day)
);
""";
await ExecuteAsync(code);

// Each strategy gets a day and a callback that sends the mails and takes a while.
var strategies = new Dictionary<string, Func<NpgsqlConnection, string, Barrier, Func<Task>, Task>>
{
    ["c"] = async (connection, day, _, send) =>
    {
        if (await RunAsync(connection, $"INSERT INTO job_runs (job, day) VALUES ('reminders', '{day}') ON CONFLICT DO NOTHING") == 1) await send();
    },
    ["a"] = async (connection, day, looked, send) =>
    {
        var found = await ScalarAsync(connection, $"SELECT 1 FROM job_runs WHERE job = 'reminders' AND day = '{day}'") is not null;
        looked.SignalAndWait(TimeSpan.FromSeconds(3));
        if (found) return;
        await send();
        await RunAsync(connection, $"INSERT INTO job_runs (job, day) VALUES ('reminders', '{day}') ON CONFLICT DO NOTHING");
    },
    ["b"] = async (connection, _, looked, send) =>
    {
        var locked = (bool)(await ScalarAsync(connection, "SELECT pg_try_advisory_lock(7)"))!;
        looked.SignalAndWait(TimeSpan.FromSeconds(3));
        if (!locked) return;
        await send();
        await ScalarAsync(connection, "SELECT pg_advisory_unlock(7)");
    },
    ["d"] = async (connection, day, looked, send) =>
    {
        await using var transaction = await connection.BeginTransactionAsync();
        await ScalarAsync(connection, $"SELECT 1 FROM job_runs WHERE job = 'reminders' AND day = '{day}' FOR UPDATE");
        looked.SignalAndWait(TimeSpan.FromSeconds(3));
        await send();
        await transaction.CommitAsync();
    },
};
var results = new Dictionary<string, string>();
foreach (var (option, strategy) in strategies)
{
    await ExecuteAsync("DELETE FROM job_runs");
    results[option] = $"{await SendsAsync(strategy, "2026-12-28")} and {await SendsAsync(strategy, "2026-12-29")}";
}

var controls = results.Count == 4;
var observed = $"rounds of mails on two days: {string.Join(", ", results.OrderBy(r => r.Key).Select(r => $"{r.Key} {r.Value}"))}";
var options = results.ToDictionary(r => r.Key, r => r.Value == "1 and 1");
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL task-scheduling-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS task-scheduling-003: {observed}; only option {marked} matches");
return 0;

// One day: two instances start at the same moment, and the third one when the first two are done. The barrier holds both
// back between looking and sending, so that the order of their steps doesn't depend on luck.
async Task<int> SendsAsync(Func<NpgsqlConnection, string, Barrier, Func<Task>, Task> strategy, string day)
{
    var rounds = 0;
    using var together = new Barrier(2);
    await Task.WhenAll(Task.Run(() => InstanceAsync(together)), Task.Run(() => InstanceAsync(together)));
    using var alone = new Barrier(1);
    await InstanceAsync(alone);
    return rounds;

    async Task InstanceAsync(Barrier looked)
    {
        await using var connection = await database.OpenConnectionAsync();
        await strategy(connection, day, looked, async () =>
        {
            Interlocked.Increment(ref rounds);
            await Task.Delay(300);
        });
    }
}

static async Task<int> RunAsync(NpgsqlConnection connection, string sql)
{
    await using var command = new NpgsqlCommand(sql, connection);
    return await command.ExecuteNonQueryAsync();
}

static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql)
{
    await using var command = new NpgsqlCommand(sql, connection);
    return await command.ExecuteScalarAsync();
}

async Task ExecuteAsync(string sql)
{
    await using var connection = await database.OpenConnectionAsync();
    await RunAsync(connection, sql);
}
