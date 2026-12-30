#:package MongoDB.Driver@3.14.2
#:package Testcontainers.MongoDb@4.17.0
#:property PublishAot=false

// Check for mongodb-002 (marked answer: a). Needs Docker.
// Runs the question's query on 50,000 orders in MongoDB 8.0, once with each index, and explains exactly the command that
// the driver sent. The customer has no order among the newest ones. An option matches if the plan has no SORT stage and
// every index entry it read belongs to the customer, apart from the few it needs to find its place in the index.

using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Events;
using Testcontainers.MongoDb;

const string marked = "a";
const int customerId = 7;

// On Linux kernels 6.19 to 7.0.13, MongoDB 8.0 starts only when glibc's rseq is on; then it uses per-thread caches.
await using var container = new MongoDbBuilder("mongo:8.0.40").WithEnvironment("GLIBC_TUNABLES", "glibc.pthread.rseq=1").Build();
await container.StartAsync();
BsonDocument? find = null;
var settings = MongoClientSettings.FromConnectionString(container.GetConnectionString());
settings.ClusterConfigurator = cluster => cluster.Subscribe<CommandStartedEvent>(e =>
{
    if (e.CommandName == "find") find = e.Command.DeepClone().AsBsonDocument;
});
using var client = new MongoClient(settings);
var shop = client.GetDatabase("shop");
var orders = shop.GetCollection<Order>("orders");

var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
// 50 customers with 1,000 orders each. The orders of customer 7 are older than the last 5,000 of the others.
await orders.InsertManyAsync(Enumerable.Range(0, 50_000).Select(i => new Order
{
    CustomerId = i % 50,
    Total = i * 7919 % 200,
    CreatedAt = start.AddMinutes(i % 50 == customerId ? i - 5_000 : i),
}));
var ownOrders = await orders.CountDocumentsAsync(o => o.CustomerId == customerId);

var indexes = new Dictionary<string, string>
{
    ["a"] = "{ CustomerId: 1, CreatedAt: -1, Total: 1 }",
    ["b"] = "{ CustomerId: 1, Total: 1, CreatedAt: -1 }",
    ["c"] = "{ CreatedAt: -1, CustomerId: 1, Total: 1 }",
    ["d"] = "{ Total: 1, CustomerId: 1, CreatedAt: -1 }",
};
var results = new Dictionary<string, Plan>();
foreach (var (option, keys) in indexes)
{
    var name = await orders.Indexes.CreateOneAsync(new CreateIndexModel<Order>(keys));
    var page = await QuestionAsync(orders);
    results[option] = await ExplainAsync(page);
    await orders.Indexes.DropOneAsync(name);
}

var controls = results.Values.All(plan => plan is { UsesIndex: true, Orders: 20 });
var matching = results.Where(r => controls && !r.Value.Sorts && r.Value.Keys <= ownOrders).Select(r => r.Key).ToArray();
var observed = $"the customer has {ownOrders} orders; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL mongodb-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS mongodb-002: {observed}; only option {marked} matches");
return 0;

async Task<Plan> ExplainAsync(List<Order> page)
{
    var command = new BsonDocument(find!.Where(element => element.Name is "find" or "filter" or "sort" or "limit"));
    var explained = await shop.RunCommandAsync<BsonDocument>(new BsonDocument { { "explain", command }, { "verbosity", "executionStats" } });
    var plan = explained["queryPlanner"]["winningPlan"].ToJson();
    return new Plan(plan.Contains("\"IXSCAN\""), plan.Contains("\"SORT\""), explained["executionStats"]["totalKeysExamined"].ToInt64(), page.Count);
}

static async Task<List<Order>> QuestionAsync(IMongoCollection<Order> orders)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var page = await orders
    .Find(o => o.CustomerId == customerId && o.Total >= 100)
    .SortByDescending(o => o.CreatedAt)
    .Limit(20)
    .ToListAsync();
// --- end snippet statements ---
#pragma warning restore format
    return page;
}

public sealed class Order
{
    public ObjectId Id { get; set; }
    public int CustomerId { get; set; }
    public int Total { get; set; }
    public DateTime CreatedAt { get; set; }
}

sealed record Plan(bool UsesIndex, bool Sorts, long Keys, int Orders);
