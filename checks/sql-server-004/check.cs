#:package Microsoft.Data.SqlClient@7.1.2
#:package Testcontainers.MsSql@4.17.0
#:property PublishAot=false

// Check for sql-server-004 (marked answer: b). Needs Docker.
// Creates the question's procedure in SQL Server 2025 with 300,000 orders and replays the night: the page calls it first,
// then the report runs, then sp_recompile and the report again. The actual plans show the logical reads and the
// parameter value that a plan was compiled for. The slow report must read at least 20 times as many pages as the fast
// one. Option a needs the slow report to wait for a lock, b needs it to run with the page's plan, c needs sp_recompile
// to change the index, and d needs the slow report's plan to be compiled for its own value.

using System.Globalization;
using System.Xml.Linq;
using DotNet.Testcontainers.Containers;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

const string marked = "b";

// The question's code, unchanged.
const string procedure = """
    CREATE PROCEDURE OrdersSince @since datetime2 AS
    SELECT Id, CreatedAt, CustomerId, Total
    FROM Orders
    WHERE CreatedAt >= @since;
    """;

await using var container = await StartAsync();
await using var connection = new SqlConnection(container.GetConnectionString());
await connection.OpenAsync();
await ExecuteAsync("""
    CREATE TABLE Orders (Id int IDENTITY PRIMARY KEY, CreatedAt datetime2 NOT NULL, CustomerId int NOT NULL, Total decimal(10,2) NOT NULL, Note char(100) NOT NULL);
    INSERT INTO Orders (CreatedAt, CustomerId, Total, Note)
    SELECT DATEADD(MINUTE, value, '2026-01-01'), value % 1000, 10, 'x' FROM GENERATE_SERIES(1, 300000);
    CREATE INDEX IX_Orders_CreatedAt ON Orders (CreatedAt);
    """);
await ExecuteAsync(procedure);

var lastHour = new DateTime(2026, 1, 1).AddMinutes(300_000 - 60);
var wholeYear = new DateTime(2026, 1, 1);

var page = await CallAsync(lastHour);
var slowReport = await CallAsync(wholeYear);
var indexBefore = await IndexAsync();
await ExecuteAsync("EXEC sp_recompile 'OrdersSince'");
var fastReport = await CallAsync(wholeYear);
var indexAfter = await IndexAsync();

var controls = page.Rows == 61 && slowReport.Rows == 300_000 && fastReport.Rows == 300_000 && slowReport.Reads >= 20 * fastReport.Reads;
var matching = new Dictionary<string, bool>
{
    ["a"] = slowReport.LockWait,
    ["b"] = slowReport.CompiledFor == lastHour && fastReport.CompiledFor == wholeYear,
    ["c"] = indexBefore != indexAfter,
    ["d"] = slowReport.CompiledFor == wholeYear,
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"page: {page}; report: {slowReport}; report after sp_recompile: {fastReport}; index unchanged by sp_recompile: {indexBefore == indexAfter}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL sql-server-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS sql-server-004: {observed}; only option {marked} matches");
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

// The first page of the index, which a rebuild would move, and its fragmentation.
async Task<string> IndexAsync()
{
    await using var command = new SqlCommand("""
        SELECT CONCAT(CONVERT(varchar(20), u.first_page, 2), ' ', s.avg_fragmentation_in_percent)
        FROM sys.indexes i
        JOIN sys.partitions p ON p.object_id = i.object_id AND p.index_id = i.index_id
        JOIN sys.system_internals_allocation_units u ON u.container_id = p.partition_id
        CROSS APPLY sys.dm_db_index_physical_stats(DB_ID(), i.object_id, i.index_id, NULL, 'LIMITED') s
        WHERE i.name = 'IX_Orders_CreatedAt'
        """, connection);
    return (string)(await command.ExecuteScalarAsync())!;
}

async Task<Call> CallAsync(DateTime since)
{
    await ExecuteAsync("SET STATISTICS XML ON");
    var rows = 0;
    string xml;
    await using (var command = new SqlCommand("EXEC OrdersSince @since", connection))
    {
        command.Parameters.AddWithValue("@since", since).SqlDbType = System.Data.SqlDbType.DateTime2;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) rows++;
        // The actual plan follows the rows as a result set of its own.
        await reader.NextResultAsync();
        await reader.ReadAsync();
        xml = reader.GetString(0);
    }

    await ExecuteAsync("SET STATISTICS XML OFF");
    var plan = XDocument.Parse(xml).Descendants().ToList();
    var compiled = (string)plan.First(e => e.Name.LocalName == "ColumnReference" && e.Attribute("ParameterCompiledValue") is not null).Attribute("ParameterCompiledValue")!;
    return new Call(rows,
        plan.Where(e => e.Name.LocalName == "RunTimeCountersPerThread").Sum(e => (long?)e.Attribute("ActualLogicalReads") ?? 0),
        DateTime.Parse(compiled.Trim('\''), CultureInfo.InvariantCulture),
        plan.Any(e => e.Name.LocalName == "Wait" && ((string)e.Attribute("WaitType")!).StartsWith("LCK_", StringComparison.Ordinal)));
}

sealed record Call(int Rows, long Reads, DateTime CompiledFor, bool LockWait);
