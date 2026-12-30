#:package Microsoft.Data.SqlClient@7.1.2
#:package Testcontainers.MsSql@4.17.0
#:property PublishAot=false

// Check for sql-server-001 (marked answer: c). Needs Docker.
// Runs the question's code on 200,000 customers in SQL Server 2025 and reads the operator on the email index from the
// actual plan. The question's code must scan. An option matches if the query seeks once the cause it names is gone: a
// uses a case-sensitive collation of the same family, b leaves out Name, c passes a varchar parameter, d declares the
// length. As a control, the scan must convert the column.

using System.Data;
using System.Xml.Linq;
using DotNet.Testcontainers.Containers;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

const string marked = "c";
const string email = "customer777@example.com";

await using var container = await StartAsync();
await using var connection = new SqlConnection(container.GetConnectionString());
await connection.OpenAsync();
await ExecuteAsync("""
    CREATE TABLE Customers (
        Id int IDENTITY PRIMARY KEY,
        Name nvarchar(100) NOT NULL,
        Email varchar(200) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        EmailCaseSensitive varchar(200) COLLATE SQL_Latin1_General_CP1_CS_AS NOT NULL);
    INSERT INTO Customers (Name, Email, EmailCaseSensitive)
    SELECT N'Customer', CONCAT('customer', value, '@example.com'), CONCAT('customer', value, '@example.com')
    FROM GENERATE_SERIES(1, 200000);
    CREATE UNIQUE INDEX IX_Email ON Customers (Email);
    CREATE UNIQUE INDEX IX_EmailCaseSensitive ON Customers (EmailCaseSensitive);
    """);

await ExecuteAsync("SET STATISTICS XML ON");
var question = await QuestionAsync(connection, email);
var results = new Dictionary<string, Plan>
{
    ["a"] = await PlanAsync("SELECT Id, Name FROM Customers WHERE EmailCaseSensitive = @email", new SqlParameter("@email", email)),
    ["b"] = await PlanAsync("SELECT Id FROM Customers WHERE Email = @email", new SqlParameter("@email", email)),
    ["c"] = await PlanAsync("SELECT Id, Name FROM Customers WHERE Email = @email", new SqlParameter("@email", SqlDbType.VarChar, 200) { Value = email }),
    ["d"] = await PlanAsync("SELECT Id, Name FROM Customers WHERE Email = @email", new SqlParameter("@email", SqlDbType.NVarChar, 200) { Value = email }),
};

var controls = question is { Operator: "Index Scan", ConvertsColumn: true, Rows: 1 } && results.Values.All(plan => plan.Rows == 1);
var matching = results.Where(r => controls && r.Value.Operator == "Index Seek").Select(r => r.Key).ToArray();
var observed = $"the question's code: {question}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL sql-server-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS sql-server-001: {observed}; only option {marked} matches");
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

async Task ExecuteAsync(string sql)
{
    await using var command = new SqlCommand(sql, connection);
    await command.ExecuteNonQueryAsync();
}

async Task<Plan> PlanAsync(string sql, SqlParameter parameter)
{
    await using var command = new SqlCommand(sql, connection);
    command.Parameters.Add(parameter);
    await using var reader = await command.ExecuteReaderAsync();
    return await ReadPlanAsync(reader);
}

static async Task<Plan> QuestionAsync(SqlConnection connection, string email)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
await using var command = new SqlCommand(
    "SELECT Id, Name FROM Customers WHERE Email = @email", connection);
command.Parameters.AddWithValue("@email", email);
await using var reader = await command.ExecuteReaderAsync();
// --- end snippet statements ---
#pragma warning restore format
    return await ReadPlanAsync(reader);
}

// With STATISTICS XML on, the actual plan follows the rows as a result set of its own.
static async Task<Plan> ReadPlanAsync(SqlDataReader reader)
{
    var rows = 0;
    while (await reader.ReadAsync()) rows++;
    await reader.NextResultAsync();
    await reader.ReadAsync();
    var xml = reader.GetString(0);
    var access = XDocument.Parse(xml).Descendants().Where(e => e.Name.LocalName == "RelOp").Select(e => (string)e.Attribute("PhysicalOp")!)
        .First(name => name is "Index Seek" or "Index Scan");
    return new Plan(access, xml.Contains("CONVERT_IMPLICIT(nvarchar(200),[master].[dbo].[Customers].[Email]"), rows);
}

sealed record Plan(string Operator, bool ConvertsColumn, int Rows);
