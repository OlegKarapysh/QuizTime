// Check for dotnet-003 (marked answer: a).
// Saves an upload of 5,000 bytes with the question's method and compares what was read and what was stored. Option c
// needs a cleared array to give a file of the right size, option b an array that is back in the pool while a slow
// file is still being written, and option d a read of more than 5,000 bytes. Writing only the first 5,000 bytes must
// give the right size.

using System.Buffers;

const string marked = "a";

// --- snippet statements ---
static async Task SaveAsync(Stream upload, int length, Stream file)
{
    var buffer = ArrayPool<byte>.Shared.Rent(length);
    await upload.ReadExactlyAsync(buffer, 0, length);
    await file.WriteAsync(buffer);
    ArrayPool<byte>.Shared.Return(buffer);
}
// --- end snippet statements ---

const int length = 5000;
var upload = new MemoryStream(Enumerable.Repeat((byte)'x', 20_000).ToArray());
var file = new MemoryStream();
await SaveAsync(upload, length, file);
var read = upload.Position;

var cleared = new MemoryStream();
var buffer = ArrayPool<byte>.Shared.Rent(length);
Array.Clear(buffer);
await new MemoryStream(new byte[length]).ReadExactlyAsync(buffer, 0, length);
await cleared.WriteAsync(buffer);
ArrayPool<byte>.Shared.Return(buffer);

var sliced = new MemoryStream();
buffer = ArrayPool<byte>.Shared.Rent(length);
await sliced.WriteAsync(buffer.AsMemory(0, length));
ArrayPool<byte>.Shared.Return(buffer);

var slow = new SlowStream();
var saving = SaveAsync(new MemoryStream(new byte[length]), length, slow);
var next = ArrayPool<byte>.Shared.Rent(length);
var returnedEarly = ReferenceEquals(next, slow.Array);
slow.Finish.SetResult();
await saving;

var controls = file.Length > length && slow.Array is not null;
var observed = $"for {length} bytes the method reads {read} and stores {file.Length}; with a cleared array it stores {cleared.Length}, "
    + $"with only the first {length} bytes {sliced.Length}; the array is back in the pool while the file is written: {returnedEarly}";
var options = new Dictionary<string, bool>
{
    ["a"] = read == length && buffer.Length == file.Length && sliced.Length == length,
    ["b"] = returnedEarly,
    ["c"] = cleared.Length == length,
    ["d"] = read > length,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL dotnet-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS dotnet-003: {observed}; only option {marked} matches");
return 0;

class SlowStream : MemoryStream
{
    public TaskCompletionSource Finish { get; } = new();
    public byte[]? Array { get; private set; }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        System.Runtime.InteropServices.MemoryMarshal.TryGetArray(buffer, out var segment);
        Array = segment.Array;
        await Finish.Task;
    }
}
