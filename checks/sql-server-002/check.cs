#:package Microsoft.Data.SqlClient@7.1.2
#:package Testcontainers.MsSql@4.17.0
#:property PublishAot=false

// Check for sql-server-002 (marked answer: d). Needs Docker.
// Changes a price from 10 to 12 in an open transaction on SQL Server 2025 and reads it on a second connection, which
// gives up after waiting 2 seconds. The question's database, created without options, must make the reader wait. An
// option matches if the reader gets the committed price at once. As a control, a reader that asks for SNAPSHOT must get
// it with option b's setting.

using DotNet.Testcontainers.Containers;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

const string marked = "d";

await using var container = await StartAsync();

var question = await ReadDuringImportAsync("Question");
var snapshot = await ReadDuringImportAsync("Snapshot", setting: "ALLOW_SNAPSHOT_ISOLATION ON", level: "SNAPSHOT");
var results = new Dictionary<string, string>
{
    ["a"] = await ReadDuringImportAsync("A", hint: "WITH (NOLOCK)"),
    ["b"] = await ReadDuringImportAsync("B", setting: "ALLOW_SNAPSHOT_ISOLATION ON"),
    ["c"] = await ReadDuringImportAsync("C", level: "REPEATABLE READ"),
    ["d"] = await ReadDuringImportAsync("D", setting: "READ_COMMITTED_SNAPSHOT ON"),
};

var controls = question == "waits" && snapshot == "committed price";
var matching = results.Where(r => controls && r.Value == "committed price").Select(r => r.Key).ToArray();
var observed = $"the question's database: {question}; SNAPSHOT: {snapshot}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL sql-server-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS sql-server-002: {observed}; only option {marked} matches");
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

async Task<string> ReadDuringImportAsync(string database, string? setting = null, string hint = "", string level = "READ COMMITTED")
{
    await using (var master = await OpenAsync("master"))
    {
        await ExecuteAsync(master, $"CREATE DATABASE {database}");
        if (setting is not null) await ExecuteAsync(master, $"ALTER DATABASE {database} SET {setting}");
    }

    await using var import = await OpenAsync(database);
    await ExecuteAsync(import, "CREATE TABLE Products (Id int PRIMARY KEY, Price decimal(10,2) NOT NULL); INSERT INTO Products VALUES (1, 10);");
    await ExecuteAsync(import, "BEGIN TRANSACTION; UPDATE Products SET Price = 12;");

    await using var page = await OpenAsync(database);
    await ExecuteAsync(page, $"SET LOCK_TIMEOUT 2000; SET TRANSACTION ISOLATION LEVEL {level};");
    try
    {
        await using var command = new SqlCommand($"SELECT Price FROM Products {hint} WHERE Id = 1", page);
        return await command.ExecuteScalarAsync() is 10m ? "committed price" : "uncommitted price";
    }
    // 1222: Lock request time out period exceeded.
    catch (SqlException exception) when (exception.Number == 1222)
    {
        return "waits";
    }
}

async Task<SqlConnection> OpenAsync(string database)
{
    var connection = new SqlConnection(new SqlConnectionStringBuilder(container.GetConnectionString()) { InitialCatalog = database, Pooling = false }.ConnectionString);
    await connection.OpenAsync();
    return connection;
}

static async Task ExecuteAsync(SqlConnection connection, string sql)
{
    await using var command = new SqlCommand(sql, connection);
    await command.ExecuteNonQueryAsync();
}
