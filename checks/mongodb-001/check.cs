#:package MongoDB.Driver@3.14.2
#:package Testcontainers.MongoDb@4.17.0
#:property PublishAot=false

// Check for mongodb-001 (marked answer: b). Needs Docker.
// Replays the two requests on one MongoDB 8.0 server: the question's code loads the order, then another request saves
// a new address, then the question's code replaces the order. The old address must be back. Option a needs one of the
// writes to have no effect, b needs the replacement to contain the old address, c needs the driver to send only some of
// the properties, and d needs a second server to read from. As a control, an update of Status alone must keep the address.

using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Events;
using Testcontainers.MongoDb;

const string marked = "b";

// On Linux kernels 6.19 to 7.0.13, MongoDB 8.0 starts only when glibc's rseq is on; then it uses per-thread caches.
await using var container = new MongoDbBuilder("mongo:8.0.40").WithEnvironment("GLIBC_TUNABLES", "glibc.pthread.rseq=1").Build();
await container.StartAsync();
var updates = new List<BsonDocument>();
var settings = MongoClientSettings.FromConnectionString(container.GetConnectionString());
settings.ClusterConfigurator = cluster => cluster.Subscribe<CommandStartedEvent>(e =>
{
    if (e.CommandName == "update") updates.Add(e.Command["updates"][0].DeepClone().AsBsonDocument);
});
using var client = new MongoClient(settings);
var orders = client.GetDatabase("shop").GetCollection<Order>("orders");

var question = await ReplayAsync(QuestionAsync);
var onlyStatus = await ReplayAsync(async (id, loaded) =>
{
    await loaded();
    await orders.UpdateOneAsync(o => o.Id == id, Builders<Order>.Update.Set(o => o.Status, "paid"));
});
var hello = await client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1));

var controls = question.Saved is { Status: "paid", Address: "old" } && onlyStatus.Saved is { Status: "paid", Address: "new" };
var matching = new Dictionary<string, bool>
{
    ["a"] = question.AddressModified != 1 || question.Writes.Count != 2,
    ["b"] = question.Writes[^1]["u"].AsBsonDocument.GetValue("Address", "") == "old",
    ["c"] = !question.Writes[^1]["u"].AsBsonDocument.Contains("Address"),
    ["d"] = hello.Contains("setName"),
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"saved: {question.Saved.Status}, {question.Saved.Address} address; the address request changed {question.AddressModified} document; " +
    $"the question's code sent {question.Writes[^1]["u"].ToJson()}; with an update of the status alone: {onlyStatus.Saved.Address} address; replica set: {hello.Contains("setName")}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL mongodb-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS mongodb-001: {observed}; only option {marked} matches");
return 0;

async Task<(Order Saved, long AddressModified, List<BsonDocument> Writes)> ReplayAsync(Func<ObjectId, Func<Task>, Task> request)
{
    var id = ObjectId.GenerateNewId();
    await orders.InsertOneAsync(new Order { Id = id, Status = "new", Address = "old" });
    updates.Clear();
    var modified = 0L;
    await request(id, async () =>
    {
        var order = await orders.Find(o => o.Id == id).SingleAsync();
        order.Address = "new";
        modified = (await orders.ReplaceOneAsync(o => o.Id == id, order)).ModifiedCount;
    });
    return (await orders.Find(o => o.Id == id).SingleAsync(), modified, [.. updates]);
}

async Task QuestionAsync(ObjectId id, Func<Task> otherRequest)
{
    // The other request comes after the question's code has loaded the order, and before it saves it.
    var orders = new PausingOrders(client.GetDatabase("shop").GetCollection<Order>("orders"), otherRequest);
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var order = await orders.Find(o => o.Id == id).SingleAsync();
order.Status = "paid";
await orders.ReplaceOneAsync(o => o.Id == id, order);
// --- end snippet statements ---
#pragma warning restore format
}

public sealed class Order
{
    public ObjectId Id { get; set; }
    public string Status { get; set; } = "";
    public string Address { get; set; } = "";
}

/// <summary>Passes the two calls of the question on to the collection, and runs the other request before the replacement.</summary>
sealed class PausingOrders(IMongoCollection<Order> orders, Func<Task> otherRequest)
{
    public IFindFluent<Order, Order> Find(System.Linq.Expressions.Expression<Func<Order, bool>> filter) => orders.Find(filter);

    public async Task<ReplaceOneResult> ReplaceOneAsync(System.Linq.Expressions.Expression<Func<Order, bool>> filter, Order replacement)
    {
        await otherRequest();
        return await orders.ReplaceOneAsync(filter, replacement);
    }
}
