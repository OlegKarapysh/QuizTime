#:package AWSSDK.DynamoDBv2@4.1.100.1
#:package Testcontainers.DynamoDb@4.17.0
#:property PublishAot=false

// Check for dynamodb-002 (marked answer: b). Needs Docker.
// Runs two requests for the last piece against DynamoDB Local, with the question's code and with the change of each
// option. A barrier makes both requests read before either of them writes. The question's code must sell the piece twice
// and leave -1. An option matches if exactly one request returns true and the quantity is 0.

using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Runtime;
using Testcontainers.DynamoDb;

const string marked = "b";

await using var container = new DynamoDbBuilder("amazon/dynamodb-local:3.3.2").Build();
await container.StartAsync();
// DynamoDB Local accepts any credentials.
var credentials = new BasicAWSCredentials("local", "local");
var config = new AmazonDynamoDBConfig { ServiceURL = container.GetConnectionString(), AuthenticationRegion = "eu-west-1" };
using var setup = new AmazonDynamoDBClient(credentials, config);
await setup.CreateTableAsync(new CreateTableRequest
{
    TableName = "Stock",
    BillingMode = BillingMode.PAY_PER_REQUEST,
    AttributeDefinitions = [new("Id", ScalarAttributeType.S)],
    KeySchema = [new("Id", KeyType.HASH)],
});
var key = new Dictionary<string, AttributeValue> { ["Id"] = new("kettle") };
var one = new Dictionary<string, AttributeValue> { [":one"] = new() { N = "1" } };

var question = await SellTwiceAsync(QuestionAsync);
var results = new Dictionary<string, string>
{
    ["a"] = await SellTwiceAsync(client => TakeAsync(client, new() { UpdateExpression = "SET Quantity = Quantity - :one", ExpressionAttributeValues = one }, consistent: true)),
    ["b"] = await SellTwiceAsync(client => TakeAsync(client, new() { UpdateExpression = "SET Quantity = Quantity - :one", ConditionExpression = "Quantity >= :one", ExpressionAttributeValues = one })),
    ["c"] = await SellTwiceAsync(client => TakeAsync(client, new() { UpdateExpression = "ADD Quantity :minusOne", ExpressionAttributeValues = new() { [":minusOne"] = new() { N = "-1" } } })),
    ["d"] = await SellTwiceAsync(PutAsync),
};

var matching = results.Where(r => question == "sold 2, quantity -1" && r.Value == "sold 1, quantity 0").Select(r => r.Key).ToArray();
var observed = $"the question's code: {question}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL dynamodb-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS dynamodb-002: {observed}; only option {marked} matches");
return 0;

async Task<string> SellTwiceAsync(Func<BarrierClient, Task<bool>> sellAsync)
{
    await setup.PutItemAsync("Stock", new(key) { ["Quantity"] = new() { N = "1" } });
    using var client = new BarrierClient(credentials, config);
    var sold = await Task.WhenAll(sellAsync(client), sellAsync(client));
    var item = await setup.GetItemAsync("Stock", key, consistentRead: true);
    return $"sold {sold.Count(success => success)}, quantity {item.Item["Quantity"].N}";
}

async Task<bool> TakeAsync(BarrierClient client, UpdateItemRequest update, bool consistent = false)
{
    var stock = await client.ReadAsync(key, consistent);
    if (int.Parse(stock.Item["Quantity"].N) < 1) return false;

    (update.TableName, update.Key) = ("Stock", key);
    try
    {
        await client.UpdateItemAsync(update);
        return true;
    }
    catch (ConditionalCheckFailedException)
    {
        return false;
    }
}

async Task<bool> PutAsync(BarrierClient client)
{
    var stock = await client.ReadAsync(key, consistent: false);
    var quantity = int.Parse(stock.Item["Quantity"].N);
    if (quantity < 1) return false;

    await client.PutItemAsync("Stock", new(key) { ["Quantity"] = new() { N = $"{quantity - 1}" } });
    return true;
}

async Task<bool> QuestionAsync(BarrierClient dynamoDb)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var stock = await dynamoDb.GetItemAsync("Stock", key);
if (int.Parse(stock.Item["Quantity"].N) < 1) return false;

await dynamoDb.UpdateItemAsync(new UpdateItemRequest
{
    TableName = "Stock",
    Key = key,
    UpdateExpression = "SET Quantity = Quantity - :one",
    ExpressionAttributeValues = new() { [":one"] = new() { N = "1" } },
});
return true;
// --- end snippet statements ---
#pragma warning restore format
}

/// <summary>Holds back the answer to a read until both requests have read.</summary>
sealed class BarrierClient(AWSCredentials credentials, AmazonDynamoDBConfig config) : AmazonDynamoDBClient(credentials, config)
{
    private readonly TaskCompletionSource _bothHaveRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _reads;

    public override Task<GetItemResponse> GetItemAsync(string tableName, Dictionary<string, AttributeValue> key, CancellationToken cancellationToken = default) =>
        ReadAsync(key, consistent: false);

    public async Task<GetItemResponse> ReadAsync(Dictionary<string, AttributeValue> key, bool consistent)
    {
        var response = await GetItemAsync(new GetItemRequest { TableName = "Stock", Key = key, ConsistentRead = consistent });
        if (Interlocked.Increment(ref _reads) == 2) _bothHaveRead.SetResult();
        await _bothHaveRead.Task.WaitAsync(TimeSpan.FromSeconds(30));
        return response;
    }
}
