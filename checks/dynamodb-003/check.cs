#:package AWSSDK.DynamoDBv2@4.1.100.1
#:package Testcontainers.DynamoDb@4.17.0
#:property PublishAot=false

// Check for dynamodb-003 (marked answer: a). Needs Docker.
// Saves 1,500 orders of about 2 KB with a total of 1 each for one customer in DynamoDB Local and runs the question's
// code. The sum must be too low. Option a needs a first response of about 1 MB with a LastEvaluatedKey, b needs exactly
// 100 orders in it, c needs a consistent read to return more, and d needs a second call to return another sum. As a
// control, the SDK's paginator must find all 1,500.

using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Runtime;
using Testcontainers.DynamoDb;

const string marked = "a";
const string customerId = "customer-1";
const int orders = 1_500;

await using var container = new DynamoDbBuilder("amazon/dynamodb-local:3.3.2").Build();
await container.StartAsync();
// DynamoDB Local accepts any credentials.
var credentials = new BasicAWSCredentials("local", "local");
var config = new AmazonDynamoDBConfig { ServiceURL = container.GetConnectionString(), AuthenticationRegion = "eu-west-1" };
using var dynamoDb = new AmazonDynamoDBClient(credentials, config);
await dynamoDb.CreateTableAsync(new CreateTableRequest
{
    TableName = "Orders",
    BillingMode = BillingMode.PAY_PER_REQUEST,
    AttributeDefinitions = [new("CustomerId", ScalarAttributeType.S), new("CreatedAt", ScalarAttributeType.S)],
    KeySchema = [new("CustomerId", KeyType.HASH), new("CreatedAt", KeyType.RANGE)],
});
var note = new string('x', 1_950);
await Parallel.ForEachAsync(Enumerable.Range(0, orders), async (number, token) => await dynamoDb.PutItemAsync("Orders", new()
{
    ["CustomerId"] = new(customerId),
    ["CreatedAt"] = new($"{new DateTime(2025, 1, 1).AddHours(number):s}"),
    ["Total"] = new() { N = "1" },
    ["Note"] = new(note),
}, token));

var question = await QuestionAsync();
var again = await QuestionAsync();
var first = await dynamoDb.QueryAsync(Request());
var consistent = Request();
consistent.ConsistentRead = true;
var consistentCount = (await dynamoDb.QueryAsync(consistent)).Count;
var all = 0m;
await foreach (var page in dynamoDb.Paginators.Query(Request()).Responses) all += page.Items.Sum(item => decimal.Parse(item["Total"].N, CultureInfo.InvariantCulture));
var megabytes = first.Items.Sum(item => item.Sum(attribute => attribute.Key.Length + (attribute.Value.S?.Length ?? 2))) / 1024d / 1024d;

var controls = question < orders && question == first.Count && all == orders;
var matching = new Dictionary<string, bool>
{
    ["a"] = megabytes is > 0.95 and < 1.05 && first.LastEvaluatedKey is { Count: > 0 },
    ["b"] = first.Count == 100,
    ["c"] = consistentCount > first.Count,
    ["d"] = again != question,
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = string.Create(CultureInfo.InvariantCulture, $"sum for {orders} orders of 1: {question}, again {again}; the first response has {first.Count} orders, {megabytes:0.00} MB, ") +
    $"with LastEvaluatedKey: {first.LastEvaluatedKey is { Count: > 0 }}; with a consistent read: {consistentCount} orders; with the paginator: {all}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL dynamodb-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS dynamodb-003: {observed}; only option {marked} matches");
return 0;

static QueryRequest Request() => new()
{
    TableName = "Orders",
    KeyConditionExpression = "CustomerId = :customer AND begins_with(CreatedAt, :year)",
    ExpressionAttributeValues = new() { [":customer"] = new(customerId), [":year"] = new("2025-") },
};

async Task<decimal> QuestionAsync()
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var response = await dynamoDb.QueryAsync(new QueryRequest
{
    TableName = "Orders",
    KeyConditionExpression = "CustomerId = :customer AND begins_with(CreatedAt, :year)",
    ExpressionAttributeValues = new()
    {
        [":customer"] = new(customerId),
        [":year"] = new("2025-"),
    },
});
return response.Items.Sum(item => decimal.Parse(item["Total"].N, CultureInfo.InvariantCulture));
// --- end snippet statements ---
#pragma warning restore format
}
