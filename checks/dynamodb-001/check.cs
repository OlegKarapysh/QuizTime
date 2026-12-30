#:package AWSSDK.DynamoDBv2@4.1.100.1
#:package Testcontainers.DynamoDb@4.17.0
#:property PublishAot=false

// Check for dynamodb-001 (marked answer: d). Needs Docker.
// Saves 400 orders of about 1 KB for one customer in DynamoDB Local, 40 of them open and 2 of those among the newest 10,
// and sends the question's request. It must return 2 orders. Option a needs the response to stop at 1 MB, b needs more
// orders when the table has an index on OrderStatus, c needs more with a consistent read, and d needs 10 orders read. As
// a control, following LastEvaluatedKey must find all 40.

using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Runtime;
using Testcontainers.DynamoDb;

const string marked = "d";
const string customerId = "customer-1";

await using var container = new DynamoDbBuilder("amazon/dynamodb-local:3.3.2").Build();
await container.StartAsync();
// DynamoDB Local accepts any credentials.
var credentials = new BasicAWSCredentials("local", "local");
var config = new AmazonDynamoDBConfig { ServiceURL = container.GetConnectionString(), AuthenticationRegion = "eu-west-1" };
using var dynamoDb = new AmazonDynamoDBClient(credentials, config);
await CreateOrdersAsync(withIndex: false);

var question = await QuestionAsync();
var all = await FollowAsync(Request(consistent: false));
var consistent = await dynamoDb.QueryAsync(Request(consistent: true));
await dynamoDb.DeleteTableAsync("Orders");
await CreateOrdersAsync(withIndex: true);
var withIndex = await QuestionAsync();

var controls = question.Count == 2 && all == 40;
var matching = new Dictionary<string, bool>
{
    ["a"] = question.ScannedCount * 1024L >= 1_000_000,
    ["b"] = withIndex.Count > question.Count,
    ["c"] = consistent.Count > question.Count,
    ["d"] = question.ScannedCount == 10 && question.LastEvaluatedKey is { Count: > 0 },
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"the question's request reads {question.ScannedCount} orders and returns {question.Count}; with an index on OrderStatus: {withIndex.Count}; " +
    $"with a consistent read: {consistent.Count}; after following LastEvaluatedKey: {all}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL dynamodb-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS dynamodb-001: {observed}; only option {marked} matches");
return 0;

async Task CreateOrdersAsync(bool withIndex)
{
    var table = new CreateTableRequest
    {
        TableName = "Orders",
        BillingMode = BillingMode.PAY_PER_REQUEST,
        AttributeDefinitions = [new("CustomerId", ScalarAttributeType.S), new("CreatedAt", ScalarAttributeType.S)],
        KeySchema = [new("CustomerId", KeyType.HASH), new("CreatedAt", KeyType.RANGE)],
    };
    if (withIndex)
    {
        table.AttributeDefinitions.Add(new("OrderStatus", ScalarAttributeType.S));
        table.GlobalSecondaryIndexes =
            [new() { IndexName = "ByStatus", KeySchema = [new("OrderStatus", KeyType.HASH)], Projection = new() { ProjectionType = ProjectionType.ALL } }];
    }

    await dynamoDb.CreateTableAsync(table);
    // Every fifth order is open among the newest 200, so 2 of the newest 10.
    for (var number = 0; number < 400; number++)
    {
        await dynamoDb.PutItemAsync("Orders", new()
        {
            ["CustomerId"] = new(customerId),
            ["CreatedAt"] = new($"{new DateTime(2026, 1, 1).AddHours(number):s}"),
            ["OrderStatus"] = new(number >= 200 && number % 5 == 0 ? "open" : "closed"),
            ["Note"] = new(new string('x', 950)),
        });
    }
}

async Task<int> FollowAsync(QueryRequest request)
{
    var found = 0;
    do
    {
        var response = await dynamoDb.QueryAsync(request);
        found += response.Count ?? 0;
        request.ExclusiveStartKey = response.LastEvaluatedKey;
    }
    while (request.ExclusiveStartKey is { Count: > 0 });
    return found;
}

static QueryRequest Request(bool consistent) => new()
{
    TableName = "Orders",
    KeyConditionExpression = "CustomerId = :customer",
    FilterExpression = "OrderStatus = :open",
    ExpressionAttributeValues = new() { [":customer"] = new(customerId), [":open"] = new("open") },
    ScanIndexForward = false,
    Limit = 10,
    ConsistentRead = consistent,
};

async Task<QueryResponse> QuestionAsync()
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var response = await dynamoDb.QueryAsync(new QueryRequest
{
    TableName = "Orders",
    KeyConditionExpression = "CustomerId = :customer",
    FilterExpression = "OrderStatus = :open",
    ExpressionAttributeValues = new()
    {
        [":customer"] = new(customerId),
        [":open"] = new("open"),
    },
    ScanIndexForward = false,
    Limit = 10,
});
// --- end snippet statements ---
#pragma warning restore format
    return response;
}
