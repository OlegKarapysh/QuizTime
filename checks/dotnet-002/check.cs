// Check for dotnet-002 (marked answer: a).
// Runs the question's code once and checks that a new buffer of 200,000 bytes counts as generation 2. Then it handles
// 5,000 requests with today's code and with each option's change, and counts the generation 2 collections. Only the
// marked option may need none. As a control, buffers of 81,920 bytes, below the limit, need none either.

using System.Buffers;

const string marked = "a";

const int requests = 5000;
var photo = new MemoryStream(new byte[300_000]);
var storage = Stream.Null;

// --- snippet statements ---
var buffer = new byte[200_000];
int read;
while ((read = await photo.ReadAsync(buffer)) > 0)
{
    await storage.WriteAsync(buffer.AsMemory(0, read));
}
// --- end snippet statements ---

var generation = GC.GetGeneration(buffer);
var copied = photo.Position;
var today = await CountAsync(() => new byte[200_000], _ => { });
var results = new Dictionary<string, int>
{
    ["a"] = await CountAsync(() => ArrayPool<byte>.Shared.Rent(200_000), array => ArrayPool<byte>.Shared.Return(array)),
    ["b"] = await CountAsync(() => GC.AllocateUninitializedArray<byte>(200_000), _ => { }),
    ["c"] = await CountAsync(() => new byte[200_000], _ => GC.Collect(0)),
    ["d"] = await CountAsync(() => new byte[200_000], _ => { }, forget: true),
};
var small = await CountAsync(() => new byte[81_920], _ => { });

var controls = generation == 2 && copied == 300_000 && today > 50 && small == 0;
var observed = $"the new buffer is in generation {generation}; generation 2 collections for {requests} requests: {today} today, "
    + $"{string.Join(", ", results.OrderBy(r => r.Key).Select(r => $"{r.Key} {r.Value}"))}, {small} with 81,920 bytes";
var options = results.ToDictionary(r => r.Key, r => r.Value == 0);
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL dotnet-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS dotnet-002: {observed}; only option {marked} matches");
return 0;

// The question's code for each request, with another way to get the buffer and something to do with it after the loop.
async Task<int> CountAsync(Func<byte[]> get, Action<byte[]> after, bool forget = false)
{
    var before = GC.CollectionCount(2);
    for (var i = 0; i < requests; i++)
    {
        photo.Position = 0;
        var buffer = get();
        int read;
        while ((read = await photo.ReadAsync(buffer)) > 0)
        {
            await storage.WriteAsync(buffer.AsMemory(0, read));
        }

        after(buffer);
        if (forget) buffer = null!;
    }

    return GC.CollectionCount(2) - before;
}
