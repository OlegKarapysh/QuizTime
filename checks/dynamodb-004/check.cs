#:package AWSSDK.DynamoDBv2@4.1.100.1
#:package Testcontainers.DynamoDb@4.17.0
#:property PublishAot=false

// Check for dynamodb-004 (marked answer: c). Needs Docker.
// Saves a session that ended an hour ago in DynamoDB Local and runs the question's code at once, before the TTL task has
// deleted it. The session must count as valid. An option matches if the ended session is refused with its change and one
// that still runs is accepted. DynamoDB Local deletes within seconds, not days, so the check saves the session again
// until a read comes first. As a control, the TTL task must delete the ended session in the end, but not the one of
// option b, whose time is in milliseconds.

using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Runtime;
using Testcontainers.DynamoDb;

const string marked = "c";

await using var container = new DynamoDbBuilder("amazon/dynamodb-local:3.3.2").Build();
await container.StartAsync();
// DynamoDB Local accepts any credentials.
var credentials = new BasicAWSCredentials("local", "local");
var config = new AmazonDynamoDBConfig { ServiceURL = container.GetConnectionString(), AuthenticationRegion = "eu-west-1" };
using var dynamoDb = new AmazonDynamoDBClient(credentials, config);
await CreateSessionsAsync("Sessions", withIndex: false);
await CreateSessionsAsync("SessionsWithIndex", withIndex: true);
var (ended, running) = (DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1));

var question = await AcceptsAsync(QuestionAsync);
var results = new Dictionary<string, string>
{
    ["a"] = await AcceptsAsync(async id => (await ReadAsync("Sessions", id, consistent: true)).IsItemSet),
    ["b"] = await AcceptsAsync(QuestionAsync, milliseconds: true),
    ["c"] = await AcceptsAsync(async id => await ReadAsync("Sessions", id) is { IsItemSet: true } response
        && long.Parse(response.Item["ExpiresAt"].N) > DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
    ["d"] = await AcceptsAsync(async id => (await ReadAsync("SessionsWithIndex", id)).IsItemSet, "SessionsWithIndex"),
};

await SaveAsync("Sessions", "seconds", ended.ToUnixTimeSeconds());
await SaveAsync("Sessions", "milliseconds", ended.ToUnixTimeMilliseconds());
var deadline = DateTime.UtcNow.AddSeconds(60);
while (DateTime.UtcNow < deadline && (await ReadAsync("Sessions", "seconds")).IsItemSet) await Task.Delay(200);
var deleted = !(await ReadAsync("Sessions", "seconds")).IsItemSet;
var millisecondsStay = (await ReadAsync("Sessions", "milliseconds")).IsItemSet;

var controls = question == "ended and running" && deleted && millisecondsStay;
var matching = results.Where(r => controls && r.Value == "running").Select(r => r.Key).ToArray();
var observed = $"sessions accepted by the question's code: {question}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}")) +
    $"; deleted later: {deleted}; with milliseconds still there: {millisecondsStay}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL dynamodb-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS dynamodb-004: {observed}; only option {marked} matches");
return 0;

async Task<string> AcceptsAsync(Func<string, Task<bool>> isValidAsync, string table = "Sessions", bool milliseconds = false)
{
    long Time(DateTimeOffset time) => milliseconds ? time.ToUnixTimeMilliseconds() : time.ToUnixTimeSeconds();

    await SaveAsync(table, "running", Time(running));
    var acceptsRunning = await isValidAsync("running");
    var acceptsEnded = false;
    // The item must still be there after the call, otherwise the TTL task may have come first.
    for (var attempt = 0; ; attempt++)
    {
        await SaveAsync(table, "ended", Time(ended));
        acceptsEnded = await isValidAsync("ended");
        if ((await ReadAsync(table, "ended")).IsItemSet) break;
        if (attempt == 20) throw new InvalidOperationException("The TTL task deleted the session before each read.");
    }

    return (acceptsEnded, acceptsRunning) switch
    {
        (true, true) => "ended and running",
        (false, true) => "running",
        (true, false) => "ended",
        _ => "none",
    };
}

async Task CreateSessionsAsync(string table, bool withIndex)
{
    var request = new CreateTableRequest
    {
        TableName = table,
        BillingMode = BillingMode.PAY_PER_REQUEST,
        AttributeDefinitions = [new("Id", ScalarAttributeType.S)],
        KeySchema = [new("Id", KeyType.HASH)],
    };
    if (withIndex)
    {
        request.AttributeDefinitions.Add(new("ExpiresAt", ScalarAttributeType.N));
        request.GlobalSecondaryIndexes =
            [new() { IndexName = "ByExpiresAt", KeySchema = [new("ExpiresAt", KeyType.HASH)], Projection = new() { ProjectionType = ProjectionType.ALL } }];
    }

    await dynamoDb.CreateTableAsync(request);
    await dynamoDb.UpdateTimeToLiveAsync(new UpdateTimeToLiveRequest { TableName = table, TimeToLiveSpecification = new() { AttributeName = "ExpiresAt", Enabled = true } });
}

Task SaveAsync(string table, string id, long expiresAt) =>
    dynamoDb.PutItemAsync(table, new() { ["Id"] = new(id), ["ExpiresAt"] = new() { N = $"{expiresAt}" } });

Task<GetItemResponse> ReadAsync(string table, string id, bool consistent = false) =>
    dynamoDb.GetItemAsync(new GetItemRequest { TableName = table, Key = new() { ["Id"] = new(id) }, ConsistentRead = consistent });

async Task<bool> QuestionAsync(string sessionId)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var response = await dynamoDb.GetItemAsync(new GetItemRequest
{
    TableName = "Sessions",
    Key = new() { ["Id"] = new(sessionId) },
});
return response.IsItemSet;
// --- end snippet statements ---
#pragma warning restore format
}
