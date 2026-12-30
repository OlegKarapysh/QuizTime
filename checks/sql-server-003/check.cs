#:package Microsoft.Data.SqlClient@7.1.2
#:package Testcontainers.MsSql@4.17.0
#:property PublishAot=false

// Check for sql-server-003 (marked answer: a). Needs Docker.
// Creates the question's procedure in SQL Server 2025 and calls it with a product that doesn't exist. The call must throw
// a SqlException with number 547. Then a second connection counts the committed rows, and the first one says whether it
// still has a transaction. As a control, the same call with XACT_ABORT ON must leave nothing.

using System.Data;
using DotNet.Testcontainers.Containers;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

const string marked = "a";

// The question's code, unchanged.
const string procedure = """
    CREATE PROCEDURE AddOrder @orderId int, @customerId int, @productId int AS
    BEGIN
        SET NOCOUNT ON;
        BEGIN TRANSACTION;
        INSERT INTO Orders (Id, CustomerId) VALUES (@orderId, @customerId);
        INSERT INTO OrderLines (OrderId, ProductId) VALUES (@orderId, @productId);
        COMMIT TRANSACTION;
    END
    """;

await using var container = await StartAsync();
await using var other = await OpenAsync();
await ExecuteAsync(other, """
    CREATE TABLE Products (Id int PRIMARY KEY);
    CREATE TABLE Orders (Id int PRIMARY KEY, CustomerId int NOT NULL);
    CREATE TABLE OrderLines (OrderId int NOT NULL REFERENCES Orders (Id), ProductId int NOT NULL REFERENCES Products (Id));
    """);
await ExecuteAsync(other, procedure);

var question = await CallAsync(orderId: 1);
var abort = await CallAsync(orderId: 2, settings: "SET XACT_ABORT ON");

var controls = question.Error == 547 && abort == new Outcome(547, CommittedOrders: 0, Lines: 0, OpenTransactions: 0);
var matching = new Dictionary<string, bool>
{
    ["a"] = question is { CommittedOrders: 1, Lines: 0, OpenTransactions: 0 },
    // Options b and c both say that nothing is left; they differ only in the reason.
    ["b"] = question is { CommittedOrders: 0, Lines: 0, OpenTransactions: 0 },
    ["c"] = question is { CommittedOrders: 0, Lines: 0, OpenTransactions: 0 },
    ["d"] = question is { CommittedOrders: 0, Lines: 0, OpenTransactions: 1 },
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"the question's call: {question}; with XACT_ABORT ON: {abort}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL sql-server-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS sql-server-003: {observed}; only option {marked} matches");
return 0;

// SQL Server has no Arm image. Emulated on a busy Arm Mac, it sometimes crashes or stops answering while it starts, so
// this starts another one, up to three in all. Nothing that the question is about is repeated.
static async Task<MsSqlContainer> StartAsync()
{
    for (var attempt = 1; ; attempt++)
    {
        var container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2025-CU9-ubuntu-24.04").Build();
        try
        {
            await container.StartAsync();
            await using var connection = new SqlConnection($"{container.GetConnectionString()};Pooling=false");
            await connection.OpenAsync();
            return container;
        }
        catch (Exception exception) when (attempt < 3 && (exception is ContainerNotRunningException or SqlException))
        {
            await container.DisposeAsync();
        }
    }
}

async Task<Outcome> CallAsync(int orderId, string? settings = null)
{
    await using var shop = await OpenAsync();
    if (settings is not null) await ExecuteAsync(shop, settings);

    var error = 0;
    try
    {
        await using var command = new SqlCommand("AddOrder", shop) { CommandType = CommandType.StoredProcedure };
        command.Parameters.AddWithValue("@orderId", orderId);
        command.Parameters.AddWithValue("@customerId", 7);
        command.Parameters.AddWithValue("@productId", 99);
        await command.ExecuteNonQueryAsync();
    }
    catch (SqlException exception)
    {
        error = exception.Number;
    }

    // READPAST leaves out rows that an open transaction still locks, so this counts committed rows only.
    return new Outcome(error,
        await CountAsync(other, $"SELECT COUNT(*) FROM Orders WITH (READPAST) WHERE Id = {orderId}"),
        await CountAsync(other, $"SELECT COUNT(*) FROM OrderLines WITH (READPAST) WHERE OrderId = {orderId}"),
        await CountAsync(shop, "SELECT @@TRANCOUNT"));
}

async Task<SqlConnection> OpenAsync()
{
    var connection = new SqlConnection(new SqlConnectionStringBuilder(container.GetConnectionString()) { Pooling = false }.ConnectionString);
    await connection.OpenAsync();
    return connection;
}

static async Task ExecuteAsync(SqlConnection connection, string sql)
{
    await using var command = new SqlCommand(sql, connection);
    await command.ExecuteNonQueryAsync();
}

static async Task<int> CountAsync(SqlConnection connection, string sql)
{
    await using var command = new SqlCommand(sql, connection);
    return (int)(await command.ExecuteScalarAsync())!;
}

sealed record Outcome(int Error, int CommittedOrders, int Lines, int OpenTransactions);
