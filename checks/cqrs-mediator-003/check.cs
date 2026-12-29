#:package Npgsql@10.0.4
#:property PublishAot=false

// Check for cqrs-mediator-003 (marked answer: a). Needs PostgreSQL (QUIZTIME_PG).
// Lets the first attempt of the question's pipeline end in a real deadlock with another transaction, which commits
// before the second attempt starts. The second attempt must fail with 25P02. The checks of the options: the same
// deadlock with the two steps in the other order must succeed (a), the connection must be broken (b), the first
// attempt must have ended the transaction (c), and the other transaction must still be open (d).

using Npgsql;

const string marked = "a";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")!;
await using var setup = new NpgsqlConnection(connectionString);
await setup.OpenAsync();
await RunAsync(setup, "CREATE TABLE stock (product_id int PRIMARY KEY, quantity int NOT NULL)");

var question = await RunPipelineAsync(retryOutside: false);
var otherOrder = await RunPipelineAsync(retryOutside: true);

var controls = question is { Attempts: 2, FirstError: "40P01", Result: "25P02" };
var observed = $"retry inside the transaction: attempt 1 {question.FirstError}, attempt {question.Attempts} {question.Result}, "
    + $"state before attempt 2: {question.State}, other transaction committed: {question.OtherCommitted}, connection usable afterwards: {question.Usable}; "
    + $"retry outside: attempt 1 {otherOrder.FirstError}, attempt {otherOrder.Attempts} {otherOrder.Result}";
var options = new Dictionary<string, bool>
{
    ["a"] = otherOrder is { Attempts: 2, FirstError: "40P01", Result: "saved" },
    ["b"] = !question.Usable,
    ["c"] = question.State != "in a failed transaction",
    ["d"] = !question.OtherCommitted,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL cqrs-mediator-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS cqrs-mediator-003: {observed}; only option {marked} matches");
return 0;

async Task<(int Attempts, string FirstError, string Result, string State, bool OtherCommitted, bool Usable)> RunPipelineAsync(bool retryOutside)
{
    await RunAsync(setup, "TRUNCATE stock; INSERT INTO stock VALUES (1, 10), (2, 10)");
    await using var connection = new NpgsqlConnection(connectionString);
    await connection.OpenAsync();
    var handler = new TakeFromStock(connection, connectionString);
    IStep pipeline;
    if (retryOutside)
    {
        pipeline = new RetryStep(new TransactionStep(connection, handler));
    }
    else
    {
#pragma warning disable format
// --- snippet statements ---
pipeline = new TransactionStep(connection, new RetryStep(handler));
// --- end snippet statements ---
#pragma warning restore format
    }

    string result;
    try
    {
        await pipeline.RunAsync();
        result = "saved";
    }
    catch (PostgresException e)
    {
        result = e.SqlState;
    }

    bool usable;
    try
    {
        await RunAsync(connection, "SELECT 1");
        usable = true;
    }
    catch (Exception)
    {
        usable = false;
    }

    return (handler.Attempts, handler.FirstError, result, handler.StateBeforeSecondAttempt, handler.OtherCommitted, usable);
}

static async Task RunAsync(NpgsqlConnection connection, string sql)
{
    await using var command = new NpgsqlCommand(sql, connection);
    await command.ExecuteNonQueryAsync();
}

interface IStep
{
    Task RunAsync();
}

// The handler of the command. It updates the products in the order 1, 2 and the other transaction in the order 2, 1.
class TakeFromStock(NpgsqlConnection connection, string connectionString) : IStep
{
    public int Attempts { get; private set; }
    public string FirstError { get; private set; } = "none";
    public string StateBeforeSecondAttempt { get; private set; } = "";
    public bool OtherCommitted { get; private set; }

    public async Task RunAsync()
    {
        Attempts++;
        if (Attempts > 1)
        {
            StateBeforeSecondAttempt = await GetStateAsync();
            await UpdateAsync(connection, 1);
            await UpdateAsync(connection, 2);
            return;
        }

        await using var other = new NpgsqlConnection(connectionString);
        await other.OpenAsync();
        // Only this attempt looks for a deadlock in time, so it's always the one that PostgreSQL ends.
        await ExecuteAsync(other, "SET deadlock_timeout = '60s'");
        await ExecuteAsync(connection, "SET deadlock_timeout = '200ms'");
        await using var otherTransaction = await other.BeginTransactionAsync();
        await UpdateAsync(other, 2);
        await UpdateAsync(connection, 1);
        var otherWaits = UpdateAsync(other, 1);
        try
        {
            await UpdateAsync(connection, 2);
        }
        catch (PostgresException e)
        {
            FirstError = e.SqlState;
            throw;
        }
        finally
        {
            await otherWaits;
            await otherTransaction.CommitAsync();
            OtherCommitted = true;
        }
    }

    private async Task<string> GetStateAsync()
    {
        try
        {
            await ExecuteAsync(connection, "SELECT 1");
            return "usable";
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.InFailedSqlTransaction)
        {
            return "in a failed transaction";
        }
    }

    private static Task UpdateAsync(NpgsqlConnection on, int productId) =>
        ExecuteAsync(on, $"UPDATE stock SET quantity = quantity - 1 WHERE product_id = {productId}");

    private static async Task ExecuteAsync(NpgsqlConnection on, string sql)
    {
        await using var command = new NpgsqlCommand(sql, on);
        await command.ExecuteNonQueryAsync();
    }
}

// --- snippet types ---
class TransactionStep(NpgsqlConnection connection, IStep next) : IStep
{
    public async Task RunAsync()
    {
        await using var transaction = await connection.BeginTransactionAsync();
        await next.RunAsync();
        await transaction.CommitAsync();
    }
}

class RetryStep(IStep next) : IStep
{
    public async Task RunAsync()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await next.RunAsync();
                return;
            }
            catch (PostgresException e) when (e.SqlState == "40P01" && attempt < 3)
            {
            }
        }
    }
}
