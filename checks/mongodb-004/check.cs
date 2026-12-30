#:package MongoDB.Driver@3.14.2
#:package Testcontainers.MongoDb@4.17.0
#:property PublishAot=false

// Check for mongodb-004 (marked answer: c). Needs Docker.
// Places an order whose id exists already, with the question's code and with the change of each option, on a MongoDB 8.0
// replica set. The question's code must throw a duplicate key error and leave less stock. An option matches if the call
// still throws and the stock is as before. As a control, the marked code must take the stock for a new order.

using MongoDB.Driver;
using Testcontainers.MongoDb;

const string marked = "c";

// On Linux kernels 6.19 to 7.0.13, MongoDB 8.0 starts only when glibc's rseq is on; then it uses per-thread caches.
await using var container = new MongoDbBuilder("mongo:8.0.40").WithReplicaSet().WithEnvironment("GLIBC_TUNABLES", "glibc.pthread.rseq=1").Build();
await container.StartAsync();
using var client = new MongoClient(container.GetConnectionString());
var shop = client.GetDatabase("shop");
var stock = shop.GetCollection<Stock>("stock");
var orders = shop.GetCollection<Order>("orders");
await orders.InsertOneAsync(new Order("order-1", "kettle", 1));

var question = await StockAfterAsync("order-1", QuestionAsync);
var newOrder = await StockAfterAsync("order-2", order => WithAsync(order, passSession: true));
var results = new Dictionary<string, string>
{
    ["a"] = await StockAfterAsync("order-1", order => WithAsync(order, options: new TransactionOptions(writeConcern: WriteConcern.WMajority))),
    ["b"] = await StockAfterAsync("order-1", WithCallbackAsync),
    ["c"] = await StockAfterAsync("order-1", order => WithAsync(order, passSession: true)),
    ["d"] = await StockAfterAsync("order-1", order => WithAsync(order, options: new TransactionOptions(readConcern: ReadConcern.Snapshot))),
};

var controls = question == "duplicate key, stock 9" && newOrder == "saved, stock 9";
var matching = results.Where(r => controls && r.Value == "duplicate key, stock 10").Select(r => r.Key).ToArray();
var observed = $"stock before: 10; the question's code: {question}; option c with a new order: {newOrder}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL mongodb-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS mongodb-004: {observed}; only option {marked} matches");
return 0;

async Task<string> StockAfterAsync(string orderId, Func<Order, Task> placeAsync)
{
    await stock.ReplaceOneAsync(s => s.Id == "kettle", new Stock("kettle", 10), new ReplaceOptions { IsUpsert = true });
    var result = "saved";
    try
    {
        await placeAsync(new Order(orderId, "kettle", 1));
    }
    catch (MongoWriteException exception) when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
    {
        result = "duplicate key";
    }

    return $"{result}, stock {(await stock.Find(s => s.Id == "kettle").SingleAsync()).Quantity}";
}

async Task WithAsync(Order order, bool passSession = false, TransactionOptions? options = null)
{
    using var session = await client.StartSessionAsync();
    session.StartTransaction(options);
    try
    {
        var update = Builders<Stock>.Update.Inc(s => s.Quantity, -order.Quantity);
        await (passSession ? stock.UpdateOneAsync(session, s => s.Id == order.ProductId, update) : stock.UpdateOneAsync(s => s.Id == order.ProductId, update));
        await orders.InsertOneAsync(session, order);
        await session.CommitTransactionAsync();
    }
    catch
    {
        await session.AbortTransactionAsync();
        throw;
    }
}

async Task WithCallbackAsync(Order order)
{
    using var session = await client.StartSessionAsync();
    await session.WithTransactionAsync(async (s, token) =>
    {
        await stock.UpdateOneAsync(x => x.Id == order.ProductId, Builders<Stock>.Update.Inc(x => x.Quantity, -order.Quantity), cancellationToken: token);
        await orders.InsertOneAsync(s, order, cancellationToken: token);
        return true;
    });
}

async Task QuestionAsync(Order order)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
using var session = await client.StartSessionAsync();
session.StartTransaction();
try
{
    await stock.UpdateOneAsync(
        s => s.Id == order.ProductId,
        Builders<Stock>.Update.Inc(s => s.Quantity, -order.Quantity));
    await orders.InsertOneAsync(session, order);
    await session.CommitTransactionAsync();
}
catch
{
    await session.AbortTransactionAsync();
    throw;
}
// --- end snippet statements ---
#pragma warning restore format
}

public sealed record Stock(string Id, int Quantity);

public sealed record Order(string Id, string ProductId, int Quantity);
