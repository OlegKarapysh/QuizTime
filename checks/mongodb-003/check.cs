#:package MongoDB.Driver@3.14.2
#:package Testcontainers.MongoDb@4.17.0
#:property PublishAot=false

// Check for mongodb-003 (marked answer: d). Needs Docker.
// Saves a session that is a week old in MongoDB 8.0, creates the question's index and waits until the TTL task has run
// three times. It runs every second here instead of every 60, and it's off until the check has read a session once. The
// question's session must still be there. The other options are tested with a DateTime in the same place: a session saved
// before the index, one that is read all the time, and one that no query touches must all be deleted.

using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;
using Testcontainers.MongoDb;

const string marked = "d";

// On Linux kernels 6.19 to 7.0.13, MongoDB 8.0 starts only when glibc's rseq is on; then it uses per-thread caches.
await using var container = new MongoDbBuilder("mongo:8.0.40").WithEnvironment("GLIBC_TUNABLES", "glibc.pthread.rseq=1")
    .WithCommand("--setParameter", "ttlMonitorSleepSecs=1", "--setParameter", "ttlMonitorEnabled=false").Build();
await container.StartAsync();
using var client = new MongoClient(container.GetConnectionString());
var shop = client.GetDatabase("shop");
var weekAgo = DateTimeOffset.UtcNow.AddDays(-7);

var sessions = shop.GetCollection<Session>("sessions");
await sessions.InsertOneAsync(new Session { Id = "s1", UserId = "u1", CreatedAt = weekAgo });
await QuestionAsync(sessions);

var asDate = shop.GetCollection<SessionWithDate>("asDate");
await asDate.InsertOneAsync(new SessionWithDate { Id = "s1", CreatedAt = weekAgo });
await CreateIndexAsync(asDate);
var read = shop.GetCollection<SessionWithDate>("read");
await CreateIndexAsync(read);
await read.InsertOneAsync(new SessionWithDate { Id = "s1", CreatedAt = weekAgo });
var reads = await read.Find(s => s.Id == "s1").AnyAsync() ? 1 : 0;

var until = await TtlPassesAsync() + 3;
await client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument { { "setParameter", 1 }, { "ttlMonitorEnabled", true } });
while (await TtlPassesAsync() < until)
{
    if (await read.Find(s => s.Id == "s1").AnyAsync()) reads++;
    await Task.Delay(50);
}

// The storage statistics count documents without a query on the collection.
var left = await CountAsync("sessions");
var stored = (await shop.GetCollection<BsonDocument>("sessions").Find("{}").FirstOrDefaultAsync())?["CreatedAt"];
var (savedBeforeIndex, readAllTheTime) = (await CountAsync("asDate"), await CountAsync("read"));

var matching = new Dictionary<string, bool>
{
    ["a"] = savedBeforeIndex == 1,
    ["b"] = readAllTheTime == 1,
    ["c"] = savedBeforeIndex == 1,
    ["d"] = stored is BsonDocument && savedBeforeIndex == 0,
}.Where(option => left == 1 && reads > 0 && option.Value).Select(option => option.Key).ToArray();
var observed = $"after 3 runs of the TTL task, sessions left: {left}, with CreatedAt saved as {stored?.BsonType}; saved as a date before the index: {savedBeforeIndex}; " +
    $"saved as a date and read all the time: {readAllTheTime}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL mongodb-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS mongodb-003: {observed}; only option {marked} matches");
return 0;

async Task<long> TtlPassesAsync()
{
    var status = await client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument("serverStatus", 1));
    return status["metrics"]["ttl"]["passes"].ToInt64();
}

async Task<int> CountAsync(string collection) => (await shop.RunCommandAsync<BsonDocument>(new BsonDocument("collStats", collection)))["count"].ToInt32();

static Task CreateIndexAsync(IMongoCollection<SessionWithDate> sessions) => sessions.Indexes.CreateOneAsync(new CreateIndexModel<SessionWithDate>(
    Builders<SessionWithDate>.IndexKeys.Ascending(s => s.CreatedAt), new CreateIndexOptions { ExpireAfter = TimeSpan.FromHours(24) }));

static async Task QuestionAsync(IMongoCollection<Session> sessions)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
await sessions.Indexes.CreateOneAsync(new CreateIndexModel<Session>(
    Builders<Session>.IndexKeys.Ascending(s => s.CreatedAt),
    new CreateIndexOptions { ExpireAfter = TimeSpan.FromHours(24) }));
// --- end snippet statements ---
#pragma warning restore format
}

public class SessionWithDate
{
    public required string Id { get; set; }

    // The representation that the explanation recommends.
    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset CreatedAt { get; set; }
}

// --- snippet types ---
public class Session
{
    public required string Id { get; set; }
    public required string UserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
